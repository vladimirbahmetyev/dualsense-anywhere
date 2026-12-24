using DualSense;
using static Lab.Param;

namespace Lab;

/// <summary>Каталог эффектов. Новый эффект = ещё одна запись в этом файле, панель подхватит её сама.</summary>
public static class Catalog
{
    private const string Modes = "Режимы прошивки", Presets = "Готовые курки", Smart = "Умные курки", Sound = "Звук игры";

    // Кирпичики

    private static float N(Random r, float min, float max) => min + (max - min) * r.NextSingle();

    /// <summary>Случайное событие, в среднем rate раз в секунду.</summary>
    private static bool Chance(Random r, float rate, float dt) => r.NextSingle() < rate * dt;

    private static Param Start(int d) => new("start", "Начало", 0, 9, d, 1, "зона", Low: "начало хода", High: "до упора");
    private static Param End(int d) => new("end", "Конец", 1, 9, d, 1, "зона", Low: "начало хода", High: "до упора");
    private static Param Force(int d, string key = "force", string label = "Сила") => new(key, label, 0, 8, d, 1, "из 8", Low: "нет", High: "максимум");
    private static Param Hz(int d, int max = 60, string label = "Частота") => new("hz", label, 1, max, d, 1, "Гц");
    private static Param Power(float d = 0.6f) => Level("power", "Сила", d, "слабо", "сильно", 0.05f);

    private static void Put(Run r, string side, TriggerEffect e)
    {
        if (side is "L2" or "both") r.F.L2 = e;
        if (side is "R2" or "both") r.F.R2 = e;
    }

    /// <summary>Курок, который исполняет сама прошивка: эффект зависит только от настроек.</summary>
    private static EffectDef Fixed(string id, string group, string name, string summary, string how, Param[] ps,
        Func<Run, TriggerEffect> make, string side = "R2") =>
        new(id, Kind.Trigger, group, name, summary, how, ps, r => () => Put(r, r.Side, make(r))) { DefaultSide = side };

    /// <summary>Курок, режим которого программа меняет по ходу нажатия. У каждого курка своё состояние.</summary>
    private static EffectDef Dynamic(string id, string name, string summary, string how, Param[] ps,
        Func<Run, Func<float, TriggerEffect>> make, string side = "R2") =>
        new(id, Kind.Trigger, Smart, name, summary, how, ps, r =>
        {
            Func<float, TriggerEffect> l = make(r), rr = make(r);
            return () =>
            {
                if (r.Side != "R2") r.F.L2 = l(r.In.L2);
                if (r.Side != "L2") r.F.R2 = rr(r.In.R2);
            };
        }) { DefaultSide = side };

    private static EffectDef Rumble(string id, string name, string summary, string how, Param[] ps, Func<Run, Action> start) =>
        new(id, Kind.Rumble, "Левый и правый мотор", name, summary, how, ps, start);

    private static EffectDef Haptic(string id, string name, string summary, string how, Param[] ps, Func<Run, HapticVoice> voice) =>
        new(id, Kind.Haptic, "Точная хаптика", name, summary, how, ps, r =>
        {
            r.Voice = voice(r);
            return () => { };
        });

    private static EffectDef Light(string id, string name, string summary, string how, Param[] ps, string uses, Func<Run, Action> start) =>
        new(id, Kind.Light, "Свет", name, summary, how, ps, start) { Uses = [uses] };

    private static EffectDef Scene(string id, string group, string name, string summary, string how, Param[] ps, string[] uses, Func<Run, Action> start) =>
        new(id, Kind.Scene, group, name, summary, how, ps, start) { Uses = uses };

    private static Param[] SoundParams() =>
    [
        .. Equalizer.Bands.Select((b, i) => Level("eq" + i, b.Name, b.Default, "нет", "сильно", hint: b.Examples) with
            { Eq = b.From < 1000 ? $"{b.From}–{b.To} Гц" : $"{b.From / 1000}–{b.To / 1000} кГц" }),
        Level("quiet", "Не замечать тихое", 0.15f, "слышно всё", "только громкое", hint: "Насколько громким должен быть звук, чтобы ты его почувствовал."),
        Level("steady", "Глушить ровные звуки", 0.9f, "музыка и дождь слышны", "только всплески", hint: "Убирает музыку, гул и дождь, если они звучат непрерывно. Чтобы чувствовать дождь, опусти до нуля."),
        Level("voice", "Глушить голос", 0.9f, "голос как есть", "голос убран", hint: "Ослабляет вибрацию, пока говорят, поют или играет мелодия. Шаги и удары остаются."),
    ];

    /// <summary>Сколько остаётся от тянущихся звуков, пока звучит голос.</summary>
    private static float Unvoiced(Run r) => 1 - r.Sound.Signal.Voice * r["voice"] * (1 - r.Sound.Signal.Impact);

    /// <summary>Бас отдельно слева и справа, без ровной части.</summary>
    private static float Bass(Run r, float level)
    {
        float v = level - r.Sound.Signal.BassSlow * r["steady"] * 1.15f;
        return v < r["quiet"] * 0.6f ? 0 : Math.Min(1, v) * r["eq0"] * Unvoiced(r);
    }

    /// <summary>Сколько полосы эквалайзера доходит до рук.</summary>
    private static float Band(Run r, int band)
    {
        var s = r.Sound.Signal;
        float level = s.Bands[band], v = level - s.Steady[band] * r["steady"] * 1.15f - 0.1f * r["steady"];
        // Небольшой запас сверху убирает постоянную мелкую дрожь, а то, что его прошло, становится заметнее.
        return level < r["quiet"] || v <= 0 ? 0 : Math.Min(1, v * (1 + 0.6f * r["steady"])) * r["eq" + band] * Unvoiced(r);
    }

    /// <summary>Сила щелчка: каждая полоса вносит столько, сколько её было в звуке.</summary>
    private static float Tap(Run r, SoundSignal.Onset o)
    {
        if (o.Strength < r["quiet"]) return 0;
        // Слоги тоже начинаются резко, но слабее ударов.
        float strength = o.Strength * (1 - r.Sound.Signal.Voice * r["voice"] * (1 - SoundSignal.Sharpness(o.Strength)));
        float gain = 0;
        for (int b = 0; b < Equalizer.Count; b++) gain += o.Shares[b] * r["eq" + b];
        return strength * gain;
    }

    /// <summary>Отклики на выученные звуки. Два варианта эффекта отличаются только тем, сверяются ли они с кнопками.</summary>
    private static EffectDef Events(string id, string name, string summary, string how, float threshold, bool buttons) =>
        new(id, Kind.Haptic, Sound, name, summary, how,
            [Level("match", "Строгость", threshold, "чаще, но с ошибками", "только точные", 0.3f, 0.9f, 0.01f, hint: "Насколько звук должен быть похож на выученный."), Power(0.9f)],
            r =>
            {
                int seen = r.Sound.Signal.LastMatch.Seq, felt = seen;
                float since = 10;
                SoundSignal.Match m = r.Sound.Signal.LastMatch;
                int left = 0;
                float next = 0, step = 0;
                r.Voice = new GrainVoice((g, dt) =>
                {
                    if (r.Sound.Signal.LastMatch is var now && now.Seq != felt)
                    {
                        (felt, m, step, next) = (now.Seq, now, 0, 0);
                        left = m.Reaction switch { Reaction.Double => 2, Reaction.Rise => 6, Reaction.Trigger => 0, _ => 1 };
                    }
                    if (left == 0 || (next -= dt) > 0) return;
                    left--;
                    float p = m.Strength * r["power"];
                    switch (m.Reaction)
                    {
                        case Reaction.Ring: g.Tap(310, p, 40, 0); g.Tap(230, p * 0.5f, 3, 0); break;
                        case Reaction.Rise: g.Tap(120 + 40 * step, p * (0.3f + 0.14f * step), 4, 0); next = 0.045f; break;
                        default: g.Hit(65, p, 35, 0); g.Tap(240, p * 0.5f, 2, 0); next = 0.09f; break;
                    }
                    step++;
                });
                r.Late = () =>
                {
                    since += r.Dt;
                    if (r.Sound.Signal.LastMatch is var now && now.Seq != seen) { seen = now.Seq; if (now.Reaction == Reaction.Trigger) since = 0; }
                    if (since < 0.16f) r.F.L2 = r.F.R2 = TriggerEffect.Vibration(0, Math.Clamp((int)MathF.Round(m.Strength * r["power"] * 8), 1, 8), 40);
                };
                return () => (r.Sound.Threshold, r.Sound.UseButtons) = (r["match"], buttons);
            }) { Hears = true, Uses = ["sound-events"] };

    private static Rgb Hue(float h, float v = 1)
    {
        float C(float o) { float k = (o + h * 6) % 6; return v * (1 - Math.Clamp(Math.Min(k, 4 - k), 0, 1)); }
        return new((byte)(255 * C(5)), (byte)(255 * C(3)), (byte)(255 * C(1)));
    }

    public static EffectDef? Find(string id) => Array.Find(All, e => e.Id == id);

    // Каталог

    public static readonly EffectDef[] All =
    [
        // ── Базовые режимы прошивки ──
        Fixed("feedback", Modes, "Сопротивление", "Курок становится тугим с выбранной зоны.",
            "Режим 0x21. Мотор давит навстречу пальцу от зоны начала и до упора.",
            [Start(3), Force(5)], r => TriggerEffect.Feedback(r.Int("start"), r.Int("force"))),
        Fixed("weapon", Modes, "Спуск", "Упор, который продавливаешь, и курок проваливается.",
            "Режим 0x25. Сопротивление держится между началом (зоны 2-7) и концом (до 8), потом пропадает.",
            [new("start", "Начало", 2, 7, 3, 1, "зона", Low: "начало хода", High: "до упора"), new("end", "Конец", 3, 8, 5, 1, "зона", Low: "начало хода", High: "до упора"), Force(7)],
            r => TriggerEffect.Weapon(r.Int("start"), r.Int("end"), r.Int("force"))),
        Fixed("vibration", Modes, "Вибрация курка", "Курок дрожит с выбранной частотой.",
            "Режим 0x26. Если начало в зоне 0, дрожит и отпущенный курок. На этом построена вибрация по четырём точкам.",
            [Start(2), Force(6), Hz(20, 200)], r => TriggerEffect.Vibration(r.Int("start"), r.Int("force"), r.Int("hz"))),
        Fixed("bow", Modes, "Тетива", "Натягивается и срывается с отдачей в палец.",
            "Режим 0x22, неофициальный. Отдельно задаются сила натяжения и сила срыва в конце хода.",
            [Start(1), new("end", "Срыв", 1, 8, 6, 1, "зона", Low: "начало хода", High: "до упора"), Force(5, "force", "Натяжение"), Force(8, "snap", "Отдача срыва")],
            r => TriggerEffect.Bow(r.Int("start"), r.Int("end"), r.Int("force"), r.Int("snap"))),
        Fixed("gallop", Modes, "Галоп", "Двойные удары, похоже на лошадь или сердце.",
            "Режим 0x23, неофициальный. За цикл два удара, их положение внутри цикла настраивается.",
            [Start(1), End(9), new("first", "Первый удар", 0, 6, 1), new("second", "Второй удар", 1, 7, 3), Hz(3, 20)],
            r => TriggerEffect.Galloping(r.Int("start"), r.Int("end"), r.Int("first"), r.Int("second"), r.Int("hz"))),
        Fixed("machine", Modes, "Механизм", "Вибрация, которая чередует две силы.",
            "Режим 0x27, неофициальный. Прошивка сама переключает силу А и Б с заданным периодом.",
            [Start(1), End(9), new("a", "Сила А", 0, 7, 7, 1, "из 7", Low: "нет", High: "максимум"), new("b", "Сила Б", 0, 7, 2, 1, "из 7", Low: "нет", High: "максимум"), Hz(25), new("period", "Период", 1, 30, 4, 1, "×0,1 с")],
            r => TriggerEffect.Machine(r.Int("start"), r.Int("end"), r.Int("a"), r.Int("b"), r.Int("hz"), r.Int("period"))),
        Fixed("slope", Modes, "Нарастание", "Чем глубже жмёшь, тем туже.",
            "Режим 0x21 с разной силой по зонам. Можно сделать и наоборот: в начале туго, дальше легче.",
            [new("start", "Начало", 0, 8, 1, 1, "зона", Low: "начало хода", High: "до упора"), End(8), Force(1, "from", "Сила в начале"), Force(8, "to", "Сила в конце")],
            r => TriggerEffect.Slope(r.Int("start"), r.Int("end"), r.Int("from"), r.Int("to"))),
        Fixed("zones", Modes, "Конструктор зон", "Своя сила в каждой из 10 зон хода.",
            "Режим 0x21 напрямую. Удобно, чтобы понять, где на ходу курка находится каждая зона.",
            [.. Enumerable.Range(0, 10).Select(i => Force(i % 3 == 2 ? 7 : 0, "z" + i, "Зона " + i) with { Low = "", High = "" })],
            r => TriggerEffect.FeedbackZones([.. Enumerable.Range(0, 10).Select(i => r.Int("z" + i))])),

        // ── Готовые курки ──
        Fixed("pistol", Presets, "Пистолет", "Короткий чёткий спуск.", "Спуск (0x25) с узким упором в начале хода.",
            [Force(6)], r => TriggerEffect.Weapon(2, 4, r.Int("force"))),
        Fixed("revolver", Presets, "Револьвер", "Длинный тугой ход до щелчка.", "Спуск (0x25) с широким упором: самовзвод тянется долго.",
            [Force(8)], r => TriggerEffect.Weapon(2, 7, r.Int("force"))),
        Fixed("sniper", Presets, "Винтовка с предупреждением", "Лёгкий ход, затем стенка перед выстрелом.",
            "Сопротивление по зонам: 1-4 слабое, 5-6 почти максимальное, дальше свободно.",
            [Force(2, "slack", "Свободный ход"), Force(8, "wall", "Стенка")],
            r => { int s = r.Int("slack"), w = r.Int("wall"); return TriggerEffect.FeedbackZones([0, s, s, s, s, w, w, 0, 0, 0]); }),
        Fixed("rifle", Presets, "Автомат", "Очередь, пока держишь курок.",
            "Вибрация (0x26) с третьей зоны. Частота равна скорострельности: 10 Гц = 600 выстрелов в минуту.",
            [Force(7), Hz(10, 30, "Выстрелов в секунду")], r => TriggerEffect.Vibration(3, r.Int("force"), r.Int("hz"))),
        Fixed("chainsaw", Presets, "Бензопила", "Рычит неровно и сильно.", "Механизм (0x27): частая вибрация с быстрой сменой силы.",
            [Hz(35)], r => TriggerEffect.Machine(1, 9, 7, 4, r.Int("hz"), 1)),
        Fixed("brake", Presets, "Педаль тормоза", "Упругая, ближе к полу почти каменная.", "Нарастание сопротивления от зоны 1 до 8.",
            [Force(8, "force", "Жёсткость")], r => TriggerEffect.Slope(1, 8, 1, Math.Max(1, r.Int("force"))), "L2"),
        Fixed("ratchet", Presets, "Трещотка", "Ход с чёткими засечками.", "Тугие и свободные зоны чередуются, палец перескакивает через каждую.",
            [Force(6)], r => { int f = r.Int("force"); return TriggerEffect.FeedbackZones([0, f, 0, f, 0, f, 0, f, 0, f]); }),
        Fixed("jammed", Presets, "Заклинило", "Курок почти не продавить.", "Максимальное сопротивление с нулевой зоны. Подходит для «нет патронов» и заблокированной двери.",
            [], _ => TriggerEffect.Feedback(0, 8)),

        // ── Умные курки ──
        Dynamic("magazine", "Автомат с магазином", "Патроны кончаются, курок пустеет. Отпусти для перезарядки.",
            "Программа считает выстрелы по времени удержания. Когда магазин пуст, вибрация сменяется слабым щелчком.",
            [new("ammo", "Патронов", 3, 60, 20), Hz(10, 30, "Выстрелов в секунду"), Force(7)],
            r =>
            {
                float fired = 0;
                return pull =>
                {
                    if (pull < 0.05f) fired = 0;
                    else if (pull > 0.35f) fired += r["hz"] * r.Dt;
                    return fired < r["ammo"] ? TriggerEffect.Vibration(3, r.Int("force"), r.Int("hz")) : TriggerEffect.Weapon(2, 3, 2);
                };
            }),
        Dynamic("tremble", "Лук с усталостью", "Держишь натянутым слишком долго, и рука начинает дрожать.",
            "Сначала нарастание сопротивления. После паузы программа меняет его на вибрацию, которая усиливается.",
            [Force(7, "force", "Натяжение"), new("hold", "До дрожи", 0.3f, 5, 1.2f, 0.1f, "с")],
            r =>
            {
                float held = 0;
                return pull =>
                {
                    held = pull > 0.6f ? held + r.Dt : 0;
                    float over = held - r["hold"];
                    return over > 0
                        ? TriggerEffect.Vibration(4, 1 + (int)Math.Min(over * 2, 5), 14)
                        : TriggerEffect.Slope(1, 7, 1, Math.Max(1, r.Int("force")));
                };
            }),
        Dynamic("abs", "Тормоз с ABS", "Дожимаешь до блокировки, и педаль начинает бить.",
            "До порога работает нарастание, после порога вибрация. В игре порог заменит сигнал о блокировке колёс.",
            [Level("limit", "Порог", 0.75f, "лёгкое нажатие", "почти до упора", 0.3f, 0.95f, hint: "На какой глубине нажатия начинает бить."), Hz(18, 40), Force(6, "force", "Сила ударов")],
            r =>
            {
                bool locked = false;
                return pull =>
                {
                    locked = pull > r["limit"] - (locked ? 0.1f : 0); // зазор, чтобы режим не мигал на границе
                    return locked ? TriggerEffect.Vibration(1, r.Int("force"), r.Int("hz")) : TriggerEffect.Slope(1, 8, 1, 6);
                };
            }, "L2"),
        Dynamic("tension", "Натяжение с дрожью", "Тянется туго, а при удержании дрожит.",
            "Первые 0,15 с курок просто тугой. Если держать дальше, программа включает вибрацию, пока не отпустишь.",
            [Force(5, "pull", "Тугость"), Force(3, "hum", "Дрожь"), Hz(30, 60, "Частота дрожи")],
            r =>
            {
                float held = 0;
                return pull =>
                {
                    held = pull > 0.5f ? held + r.Dt : 0;
                    return held > 0.15f && r.Int("hum") > 0
                        ? TriggerEffect.Vibration(2, r.Int("hum"), r.Int("hz"))
                        : TriggerEffect.Slope(1, 7, 1, Math.Max(1, r.Int("pull")));
                };
            }),
        Dynamic("charge", "Заряжаемый выстрел", "Дрожь учащается, потом разряд.",
            "Пока курок зажат, программа поднимает частоту вибрации. На полном заряде курок резко твердеет до отпускания.",
            [new("time", "Время заряда", 0.5f, 5, 2, 0.1f, "с")],
            r =>
            {
                float held = 0;
                return pull =>
                {
                    held = pull > 0.2f ? held + r.Dt : 0;
                    float k = held / r["time"];
                    // Шаги по 1/10 заряда: каждое изменение отправляется отдельным отчётом.
                    int step = (int)(Math.Min(k, 1) * 10);
                    return k >= 1 ? TriggerEffect.Feedback(0, 8) : TriggerEffect.Vibration(1, 2 + step / 2, 6 + step * 4);
                };
            }),

        // ── Обычная вибрация ──
        Rumble("motors", "Моторы вручную", "Каждая сторона отдельно.",
            "Два байта в отчёте: левый мотор даёт низкий гул, правый мелкую дрожь. Именно это игра шлёт геймпаду Xbox.",
            [Level("left", "Левый", 0.5f, "выключен", "максимум", hint: "Низкий тяжёлый гул."), Level("right", "Правый", 0, "выключен", "максимум", hint: "Мелкая быстрая дрожь.")],
            r => () => r.F.Motors(r["left"], r["right"])),
        Rumble("rain", "Дождь", "Редкие капли то слева, то справа.",
            "Каждая капля это короткий импульс на случайном моторе со случайной силой и быстрым затуханием.",
            [new("rate", "Капель в секунду", 1, 60, 14), Power(0.4f), new("decay", "Длина капли", 10, 150, 35, 5, "мс")],
            r =>
            {
                var rng = new Random();
                float l = 0, rr = 0;
                return () =>
                {
                    float fade = MathF.Exp(-r.Dt * 1000 / r["decay"]);
                    l *= fade;
                    rr *= fade;
                    if (Chance(rng, r["rate"], r.Dt))
                    {
                        float p = r["power"] * N(rng, 0.3f, 1);
                        if (rng.Next(2) == 0) l = Math.Max(l, p); else rr = Math.Max(rr, p);
                    }
                    r.F.Motors(l, rr);
                };
            }),
        Rumble("heartbeat", "Сердце", "Два удара и пауза.", "Удары с интервалом 0,18 с, затем тишина до следующего цикла.",
            [new("bpm", "Пульс", 40, 180, 70, 1, "уд/мин"), Power(0.7f)],
            r =>
            {
                float phase = 0;
                return () =>
                {
                    float period = 60 / r["bpm"];
                    phase = (phase + r.Dt / period) % 1;
                    float t = phase * period;
                    float gap = Math.Min(0.18f, period * 0.35f);
                    float v = t < 0.07f ? 1 : t > gap && t < gap + 0.07f ? 0.6f : 0;
                    r.F.Motors(v * r["power"], v * r["power"] * 0.3f);
                };
            }),
        Rumble("footsteps", "Шаги", "Левая, правая, левая, правая.", "Моторы срабатывают по очереди короткими толчками.",
            [new("rate", "Шагов в секунду", 0.5f, 6, 2, 0.1f), Power(0.5f)],
            r =>
            {
                float phase = 0;
                return () =>
                {
                    phase = (phase + r.Dt * r["rate"] / 2) % 1;
                    float t = phase * 2 % 1 * (1 / r["rate"]);
                    float v = t < 0.06f ? r["power"] : 0;
                    r.F.Motors(phase < 0.5f ? v : 0, phase < 0.5f ? 0 : v);
                };
            }),
        Rumble("explosion", "Взрыв", "Удар и долгий гул. Срабатывает один раз.", "Оба мотора на максимум, затем правый гаснет быстро, а левый медленно.",
            [Power(1), new("length", "Длина", 0.2f, 3, 1, 0.1f, "с")],
            r => () =>
            {
                float k = r.T / r["length"];
                if (k >= 1) r.Finished = true;
                r.F.Motors(r["power"] * MathF.Exp(-3 * k), r["power"] * MathF.Exp(-9 * k));
            }),
        Rumble("engine", "Двигатель", "Газ на R2: обороты растут с нажатием.",
            "Моторы пульсируют с частотой, которая зависит от нажатия R2. Пример связи «вход → вибрация».",
            [Power(0.6f), Level("idle", "Холостой ход", 0.15f, "тишина", "заметная дрожь", 0, 0.5f, hint: "Дрожь, когда газ отпущен.")],
            r =>
            {
                float rpm = 0, phase = 0;
                return () =>
                {
                    rpm += (r.In.R2 - rpm) * Math.Min(1, r.Dt * 4);
                    phase = (phase + r.Dt * (6 + rpm * 24)) % 1;
                    float level = r["idle"] + rpm * (1 - r["idle"]);
                    r.F.Motors(r["power"] * level * (phase < 0.5f ? 1 : 0.35f), r["power"] * rpm * 0.7f);
                };
            }),
        Rumble("pingpong", "Перекат", "Вибрация плавно ходит слева направо.", "Сумма сил постоянна, меняется только доля каждой стороны.",
            [new("period", "Период", 0.3f, 5, 1.5f, 0.1f, "с"), Power(0.5f)],
            r => () =>
            {
                float p = 0.5f + 0.5f * MathF.Sin(r.T * MathF.Tau / r["period"]);
                r.F.Motors(r["power"] * (1 - p), r["power"] * p);
            }),

        // ── Локальная вибрация: 4 точки ──
        Scene("point", "Локальная вибрация", "Одна точка", "Вибрирует только выбранное место.",
            "Рукоятки это моторы, а L2 и R2 вибрация курков с нулевой зоны. Получается четыре независимые точки.",
            [Choice("where", "Где", 0, "L2", "R2", "Левая рукоятка", "Правая рукоятка"), Power(), Hz(30, 100, "Частота курка")],
            ["L2", "R2", "motors"], r => () => Point(r, r.Int("where"), r["power"], r.Int("hz"))),
        Scene("circle", "Локальная вибрация", "По кругу", "L2 → R2 → правая рукоятка → левая.", "Те же четыре точки включаются по очереди.",
            [new("step", "Время на точку", 0.08f, 1.5f, 0.3f, 0.02f, "с"), Power(), Hz(30, 100, "Частота курка")],
            ["L2", "R2", "motors"], r =>
            {
                int[] order = [0, 1, 3, 2];
                return () => Point(r, order[(int)(r.T / r["step"]) % 4], r["power"], r.Int("hz"));
            }),
        Scene("rain4", "Локальная вибрация", "Дождь со всех сторон", "Капли падают в рукоятки и на курки.",
            "Капля выбирает одну из четырёх точек. На курке это вибрация длиной около 40 мс.",
            [new("rate", "Капель в секунду", 1, 50, 16), Power(0.4f)],
            ["L2", "R2", "motors"], r =>
            {
                var rng = new Random();
                float l = 0, rr = 0, tl = 0, tr = 0;
                int force = 1;
                return () =>
                {
                    float fade = MathF.Exp(-r.Dt / 0.035f);
                    l *= fade;
                    rr *= fade;
                    tl -= r.Dt;
                    tr -= r.Dt;
                    if (Chance(rng, r["rate"], r.Dt))
                    {
                        float p = r["power"] * N(rng, 0.3f, 1);
                        force = 1 + (int)(p * 7);
                        switch (rng.Next(4))
                        {
                            case 0: l = p; break;
                            case 1: rr = p; break;
                            case 2: tl = 0.04f; break;
                            default: tr = 0.04f; break;
                        }
                    }
                    r.F.Motors(l, rr);
                    if (tl > 0) r.F.L2 = TriggerEffect.Vibration(0, force, 40);
                    if (tr > 0) r.F.R2 = TriggerEffect.Vibration(0, force, 40);
                };
            }),
        Scene("hit", "Локальная вибрация", "Попадание с направления", "Удар приходит с выбранной стороны. Срабатывает один раз.",
            "Ближняя сторона получает полный удар, дальняя слабый отголосок. Спереди бьют курки, сзади рукоятки.",
            [Choice("from", "Откуда", 0, "Слева", "Справа", "Спереди", "Сзади"), Power(0.9f)],
            ["L2", "R2", "motors"], r => () =>
            {
                float v = r["power"] * MathF.Exp(-r.T / 0.09f);
                int from = r.Int("from");
                r.F.Motors(from is 0 or 3 ? v : v * 0.15f, from is 1 or 3 ? v : v * 0.15f);
                if (r.T < 0.12f)
                {
                    var kick = TriggerEffect.Vibration(0, Math.Max(1, (int)(r["power"] * 8)), 25);
                    if (from is 0 or 2) r.F.L2 = kick;
                    if (from is 1 or 2) r.F.R2 = kick;
                }
                if (r.T > 0.5f) r.Finished = true;
            }),

        // ── Сцены: курки + вибрация + свет ──
        Scene("scene-rifle", "Сцены", "Стрельба из автомата", "Зажми R2: курок, отдача в руку и вспышки вместе.",
            "Курок стреляет силами прошивки. Как только нажатие прошло порог, программа добавляет толчки моторов и вспышку с той же частотой.",
            [Hz(10, 20, "Выстрелов в секунду"), Force(7, "force", "Сила курка"), Power(0.7f)],
            ["R2", "motors", "lightbar"], r =>
            {
                float t = 0;
                return () =>
                {
                    r.F.R2 = TriggerEffect.Vibration(3, r.Int("force"), r.Int("hz"));
                    bool firing = r.In.R2 > 0.35f;
                    t = firing ? t + r.Dt : 0;
                    float shot = firing ? MathF.Exp(-(t * r["hz"] % 1) / r["hz"] / 0.03f) : 0;
                    r.F.Motors(shot * r["power"] * 0.5f, shot * r["power"]);
                    r.F.Light = new((byte)(255 * shot), (byte)(140 * shot), 0);
                };
            }),
        Scene("scene-bow", "Сцены", "Лук", "Тяни R2: напряжение растёт в правой руке, выстрел уходит в левую.",
            "Правый мотор усиливается с натяжением. После глубокого натяжения отпускание даёт хлопок в левую рукоятку.",
            [Force(6, "force", "Натяжение"), Power(0.8f)],
            ["R2", "motors"], r =>
            {
                float peak = 0, release = 1;
                return () =>
                {
                    r.F.R2 = TriggerEffect.Slope(1, 7, 1, Math.Max(1, r.Int("force")));
                    float pull = r.In.R2;
                    peak = Math.Max(peak, pull);
                    release += r.Dt;
                    if (pull < 0.15f) { if (peak > 0.6f) release = 0; peak = 0; }
                    float snap = MathF.Exp(-release / 0.06f);
                    float creak = pull > 0.2f && peak - pull < 0.1f ? (pull - 0.2f) * 0.25f : 0;
                    r.F.Motors(snap * r["power"], creak * r["power"]);
                };
            }),
        Scene("scene-car", "Сцены", "Машина", "R2 газ, L2 тормоз с ABS, корпус гудит от оборотов.",
            "Лайтбар работает тахометром: от зелёного к красному. ABS срабатывает при тормозе глубже 75 %.",
            [Power(0.4f)],
            ["L2", "R2", "motors", "lightbar"], r =>
            {
                float rpm = 0, phase = 0;
                return () =>
                {
                    rpm += (r.In.R2 - rpm) * Math.Min(1, r.Dt * 3);
                    phase = (phase + r.Dt * (6 + rpm * 24)) % 1;
                    bool abs = r.In.L2 > 0.75f;
                    r.F.L2 = abs ? TriggerEffect.Vibration(1, 6, 18) : TriggerEffect.Slope(1, 8, 1, 6);
                    r.F.R2 = rpm > 0.92f ? TriggerEffect.Vibration(1, 2, 45) : TriggerEffect.Feedback(1, 1);
                    float v = r["power"] * (0.15f + 0.85f * rpm) * (phase < 0.5f ? 1 : 0.4f);
                    r.F.Motors(v + (abs ? 0.2f : 0), rpm * r["power"] * 0.6f);
                    r.F.Light = Hue((1 - rpm) * 0.33f);
                };
            }),

        // ── Игры ──
        new("game-hits", Kind.Haptic, "Во время игры", "Чёткие удары", "Вибрация игры превращается в точную хаптику: короткий толчок вместо гула.",
            "Программа ловит резкий рост вибрации от игры и добавляет удар: чем он сильнее, тем ниже и длиннее. Остальной рисунок вибрации идёт фоном. Слабые сигналы, вроде замаха, усиливаются.",
            [Level("punch", "Удар", 0.8f, "нет", "сильный", hint: "Короткий толчок, когда вибрация игры резко растёт."), Level("body", "Фон", 0.4f, "нет", "сильный", hint: "Остальная вибрация игры, без ударов."), Level("soft", "Слабые сигналы", 0.5f, "как в игре", "усилить", hint: "Насколько усиливать лёгкую вибрацию, например замах."),
             Level("ring", "Звон на ровных сигналах", 0.5f, "нет", "сильный", hint: "Звонкий отклик, когда игра шлёт одинаковую вибрацию на оба мотора.")],
            r =>
            {
                var detector = new HitDetector();
                // Чем больше «Слабые сигналы», тем сильнее поднимается низ шкалы, верх остаётся на месте.
                float Curve(float v) => v <= 0 ? 0 : MathF.Pow(v, 1 - 0.6f * r["soft"]) * r["body"];
                r.Voice = new LayeredVoice(
                    new ToneVoice(_ => { float a = Curve(r.GameLeft); return (60, a, a); }),
                    new ToneVoice(_ => { float a = Curve(r.GameRight) * 0.6f; return (170, a, a); }),
                    new GrainVoice((g, dt) =>
                    {
                        if (!detector.Next(r.GameLeft, r.GameRight, dt, out float s, out bool even)) return;
                        if (r.Sound.SinceSoundHit < 90) return; // этот удар уже отыгран по звуку
                        r.Sound.GameHit();
                        if (even) { g.Tap(300, r["ring"] * (0.4f + 0.6f * s), 24, 0); return; }
                        g.Hit(105 - 50 * s, r["punch"] * s, 12 + 35 * s, 0);
                        g.Tap(240, r["punch"] * s * 0.5f, 2, 0);
                    }));
                return () => { };
            }),

        new("sound-haptics", Kind.Haptic, Sound, "Звук в точную хаптику", "Эквалайзер: выбери, какие звуки игры чувствовать и насколько сильно.",
            "Столбик показывает, что сейчас звучит в игре: серое звучит ровно, синее выделяется. Дождись нужного звука, посмотри, где подпрыгнуло, и подними этот ползунок. Низкие полосы гудят в ладонях, высокие стучат мелкими каплями, резкий звук даёт щелчок.",
            SoundParams(),
            r =>
            {
                int seen = r.Sound.Signal.LastOnset.Seq;
                r.Voice = new LayeredVoice(
                    new ToneVoice(_ =>
                    {
                        var s = r.Sound.Signal;
                        return (Equalizer.Bands[0].Haptic, Bass(r, s.BassLeft), Bass(r, s.BassRight));
                    }),
                    new ToneVoice(_ =>
                    {
                        float a = Band(r, 1) * 0.6f;
                        var (left, right) = GrainVoice.Pan(r.Sound.Signal.Pan * 2);
                        return (Equalizer.Bands[1].Haptic, a * left, a * right);
                    }),
                    // Высокие звуки рукой не передать, поэтому они превращаются в мелкие капли: громче звук, чаще и сильнее капли.
                    new GrainVoice((g, dt) =>
                    {
                        for (int b = 2; b < Equalizer.Count; b++)
                            if (Band(r, b) is > 0 and var v && Chance(g.Rng, 15 + 60 * v, dt))
                                g.Tap(Equalizer.Bands[b].Haptic * N(g.Rng, 0.85f, 1.2f), v * N(g.Rng, 0.2f, 0.8f), 2, r.Sound.Signal.Pan * 2 + N(g.Rng, -0.4f, 0.4f));
                    }),
                    new GrainVoice((g, _) =>
                    {
                        var o = r.Sound.Signal.LastOnset;
                        if (o.Seq == seen) return;
                        seen = o.Seq;
                        float power = Tap(r, o), pan = Math.Clamp(o.Pan * 2, -1, 1);
                        if (power <= 0) return;
                        if (o.Bright > 0.55f) g.Tap(200 + 180 * o.Bright, power, 3, pan);
                        else g.Hit(75 + 90 * o.Bright, power, 18, pan);
                    }));
                return () => { };
            }) { Hears = true },
        new("sound-rumble", Kind.Rumble, Sound, "Звук в обычную вибрацию", "Тот же эквалайзер на обычных моторах: низкие звуки слева, высокие справа.",
            "Для сравнения и на случай, если аудиоустройство DualSense выключено. Складывается с вибрацией самой игры. С точной хаптикой вместе не работает: моторы одни и те же.",
            SoundParams(),
            r =>
            {
                int seen = r.Sound.Signal.LastOnset.Seq;
                float tap = 0;
                return () =>
                {
                    var s = r.Sound.Signal;
                    tap *= MathF.Exp(-r.Dt / 0.05f);
                    if (s.LastOnset is var o && o.Seq != seen) { seen = o.Seq; tap = Math.Max(tap, Tap(r, o)); }
                    float high = 0;
                    for (int b = 2; b < Equalizer.Count; b++) high = Math.Max(high, Band(r, b) * 0.6f);
                    r.F.Motors(Math.Max(Math.Max(Bass(r, s.BassLeft), Bass(r, s.BassRight)), Band(r, 1) * 0.7f), Math.Max(tap, high));
                };
            }) { Hears = true },
        new("sound-steps", Kind.Haptic, Sound, "Шаги", "Находит шаги под музыкой и речью и отдаёт их в ладони по очереди: левая, правая.",
            "Шаги тише музыки, поэтому эквалайзер их теряет. Этот эффект ищет не громкость, а короткий стук по центру, который повторяется в ровном ритме. Можно включить вместе с эквалайзером и «Чёткими ударами».",
            [Power(0.7f), Level("sense", "Чуткость", 0.75f, "только явные", "самые тихие", hint: "Если шаги пропадают, подними. Если стучит лишнее, опусти."),
             Level("rhythm", "Держать ритм", 0.6f, "любой стук", "только ровные шаги", hint: "Ослабляет стуки не в ритм. Первые два шага из-за этого слабее."),
             Level("tone", "Характер", 0.3f, "мягкий", "звонкий", hint: "Мягкий толкает в ладони, звонкий цокает."),
             new("lead", "Опережение", 0, 80, 15, 5, "мс", Low: "по звуку", High: "заранее", Hint: "Когда ритм пойман, толчок приходит раньше на это время и не отстаёт от шага."),
             Choice("when", "Когда", 0, "Только пока веду левый стик", "Всегда"),
             Choice("rain", "Под дождём", 0, "Молчать, пока идут капли", "Работать как обычно")],
            r =>
            {
                int seen = r.Sound.Signal.LastStep.Seq;
                float moving = 1, foot = 1, last = 0;
                double started = double.NaN;
                var ahead = new StepPredictor();
                void Knock(GrainVoice g, float p)
                {
                    if (r.Sound.Struck || r.Sound.Dripping && r.Int("rain") == 0) return;
                    foot = -foot;
                    g.Hit(60 + 110 * r["tone"], p, 28 - 16 * r["tone"], foot * 0.5f);
                    if (r["tone"] > 0.05f) g.Tap(260, p * r["tone"], 2, foot * 0.5f);
                }
                r.Voice = new GrainVoice((g, dt) =>
                {
                    var i = r.In;
                    moving = Sq(i.LeftX) + Sq(i.LeftY) > 0.06f ? 0 : moving + dt;
                    bool gated = r.Int("when") == 0;
                    if (gated && moving > 0.05f) ahead.Stop(); // герой останавливается, угадывать больше нечего
                    else if (ahead.Due(g.Time, r["lead"] / 1000)) Knock(g, last);
                    var s = r.Sound.Signal.LastStep;
                    if (s.Seq == seen) return;
                    seen = s.Seq;
                    // После отпускания стика герой ещё успевает сделать шаг.
                    if (gated && moving > 0.4f) return;
                    if (s.Gallop > 0 && r.Sound.Hooves) { ahead.Stop(); return; } // герой верхом, отвечают «Копыта»
                    float least = StepRules.Strictest + (StepRules.Weakest - StepRules.Strictest) * r["sense"];
                    if (s.Excess < least) return;
                    float p = r["power"] * (0.7f + 0.3f * Math.Min(1, (s.Excess - least) / 5)) * (1 - r["rhythm"] * (1 - s.Rhythm));
                    last = p;
                    if (double.IsNaN(started)) started = s.Time;
                    if (ahead.Heard(g.Time, (float)(s.Time - started), s.Rhythm >= 1)) Knock(g, p);
                });
                return () => { };
            }) { Hears = true },
        new("sound-hooves", Kind.Haptic, Sound, "Копыта", "Галоп верхом: короткий сухой цокот парами, а не ровные шаги.",
            "Копыта стучат неровно: короткий промежуток, длинный, и снова. По этому рисунку программа отличает галоп от бега, поэтому первые несколько секунд он идёт как «Шаги», а потом они замолкают сами. После кнопки транспорта галоп находится быстрее, а повторное нажатие сразу возвращает шаги.",
            [Power(0.7f), Level("tone", "Характер", 0.6f, "мягкий", "звонкий", hint: "Мягкий для травы, звонкий для мостовой."),
             new("lead", "Опережение", 0, 80, 15, 5, "мс", Low: "по звуку", High: "заранее", Hint: "Толчок приходит раньше на это время и не отстаёт от копыт."),
             Choice("mount", "Кнопка транспорта", 0, "Треугольник", "Вверх", "Вниз", "L3", "Нет такой"),
             Choice("when", "Когда", 0, "Только пока веду левый стик", "Всегда")],
            r =>
            {
                int seen = r.Sound.Signal.LastStep.Seq;
                double started = double.NaN;
                float side = 1, last = -1, moving = 1;
                var ahead = new PatternPredictor();
                void Knock(GrainVoice g)
                {
                    if (r.Sound.Struck) return;
                    // После длинного промежутка начинается новая пара, её первый удар слабее.
                    bool second = g.Time - last < 0.3f;
                    (last, side) = (g.Time, -side);
                    float p = r["power"] * (second ? 1 : 0.7f);
                    g.Hit(80 + 70 * r["tone"], p, 18 - 10 * r["tone"], side * 0.6f);
                    g.Tap(300, p * r["tone"], 2, side * 0.6f);
                }
                r.Voice = new GrainVoice((g, dt) =>
                {
                    moving = Sq(r.In.LeftX) + Sq(r.In.LeftY) > 0.06f ? 0 : moving + dt;
                    bool still = r.Int("when") == 0 && moving > 0.4f; // в разговоре стик отпущен, а речь бывает похожа на галоп
                    if (still) ahead.Stop();
                    else if (ahead.Due(g.Time, r["lead"] / 1000)) Knock(g);
                    var s = r.Sound.Signal.LastStep;
                    if (s.Seq == seen) return;
                    seen = s.Seq;
                    if (still || s.Gallop <= 0) { ahead.Stop(); return; }
                    if (s.Excess < GallopDetector.Weakest) return;
                    if (double.IsNaN(started)) started = s.Time;
                    if (ahead.Heard(g.Time, (float)(s.Time - started), s.Gallop)) Knock(g);
                });
                return () => r.Sound.Mount = r.Int("mount") switch { 0 => PadButtons.Triangle, 1 => PadButtons.Up, 2 => PadButtons.Down, 3 => PadButtons.L3, _ => 0 };
            }) { Hears = true },
        new("sound-hits", Kind.Haptic, Sound, "Удары", "Удары оружия, звон мечей и парирование: резкий толчок и звон, который тает вместе со звуком.",
            "Программа ловит резкие громкие звуки сразу после кнопки атаки или блока (квадрат, круг, L1, R1, L2, R2) или вибрации от игры. После одного нажатия она ждёт удара меньше секунды, а в бою, когда жмёшь подряд, дольше. Пока персонажи говорят и игра не вибрирует, эффект молчит. Один удар не отыгрывается дважды, если включены и «Чёткие удары». На время удара шаги и копыта замолкают.",
            [Power(0.8f), Level("sense", "Чуткость", 0.5f, "только сильные", "и слабые", hint: "Если удары пропадают, подними. Если толкает лишнее, опусти."),
             Level("ring", "Звон", 0.5f, "нет", "сильный", hint: "Сколько дрожи остаётся после удара, пока он звучит."),
             Choice("when", "Когда", 0, "Во время боя", "Всегда")],
            r =>
            {
                int seen = r.Sound.Signal.LastOnset.Seq;
                float tail = 0;
                var fight = new FightSense();
                r.Voice = new LayeredVoice(
                    new ToneVoice(_ =>
                    {
                        tail *= 0.996f; // за 1 мс, пропадает примерно за полсекунды
                        var s = r.Sound.Signal;
                        float loud = Math.Clamp(Math.Max(s.Bands[3] - s.Steady[3], s.Bands[4] - s.Steady[4]) * 1.5f, 0, 1);
                        float a = tail < 0.02f ? 0 : tail * loud * r["ring"] * 0.6f;
                        return (230, a, a);
                    }),
                    new GrainVoice((g, dt) =>
                    {
                        fight.Next(r.In, Math.Max(r.GameLeft, r.GameRight), dt);
                        var o = r.Sound.Signal.LastOnset;
                        if (o.Seq == seen) return;
                        seen = o.Seq;
                        if (r.Int("when") == 0 && !fight.Expects(r.Sound.Signal.Voice)) return;
                        // Слоги тоже начинаются резко, но слабее ударов.
                        float strength = o.Strength * (1 - 0.9f * r.Sound.Signal.Voice * (1 - SoundSignal.Sharpness(o.Strength)));
                        float least = 0.55f - 0.4f * r["sense"];
                        if (strength < least) return;
                        float s = Math.Min(1, 0.5f + (strength - least)), p = r["power"] * s, pan = Math.Clamp(o.Pan * 2, -0.7f, 0.7f);
                        tail = p;
                        r.Why = $"{(r.Int("when") == 0 ? fight.Why : "всегда")}, речь {r.Sound.Signal.Voice * 100:f0} %";
                        if (r.Sound.SinceGameHit < 90) return; // толчок уже был по вибрации игры, остаётся только звон
                        r.Sound.SoundHit();
                        g.Hit(100 - 40 * s, p, 12 + 20 * s, pan);
                        g.Tap(200 + 150 * o.Bright, p * 0.6f, 3, pan);
                    }));
                return () => { };
            }) { Hears = true },
        new("sound-rain", Kind.Haptic, Sound, "Дождь в игре", "Мелкие капли по всему геймпаду, пока в игре идёт дождь.",
            "Программа узнаёт дождь по ровному шороху на высоких частотах и включает капли сама. На это уходит около пяти секунд, и пару секунд капли ещё идут после дождя. «Шаги» в это время молчат, это меняется в их настройках. Водопад и сильный ветер могут сойти за дождь.",
            [Power(0.3f), Level("sense", "Чуткость", 0.5f, "только явный дождь", "и тихий", hint: "Если капли идут без дождя, опусти. Если дождь не замечен, подними."),
             new("rate", "Капель в секунду", 3, 60, 22, 1, Low: "редкие", High: "ливень"),
             Level("size", "Разные капли", 0.6f, "одинаковые", "от мелких до крупных", hint: "Крупные капли редкие и чуть глуше.")],
            r =>
            {
                float level = 0;
                r.Voice = new GrainVoice((g, dt) =>
                {
                    // Посередине порог ровно между дождём и обычным фоном из записи.
                    float target = r.Sound.Signal.RainLoud >= -81 + 10 * (0.5f - r["sense"]) ? r.Sound.Signal.Rain : 0;
                    level += (target - level) * dt / (target > level ? 1.5f : 0.7f);
                    r.Sound.Drops = level;
                    if (level < 0.05f || r.Sound.Struck || !Chance(g.Rng, r["rate"] * level, dt)) return;
                    float big = MathF.Pow((float)g.Rng.NextDouble(), 4) * r["size"]; // крупных мало
                    g.Tap(N(g.Rng, 280, 380) - 120 * big, r["power"] * (0.35f + 0.65f * big) * N(g.Rng, 0.7f, 1), 2, N(g.Rng, -1, 1));
                });
                return () => { };
            }) { Hears = true },
        Events("sound-events", "Узнавать звуки", "Отвечает на выученные звуки: парирование, ульта, урон.",
            "Звуки задаются в разделе «Выучить звуки». Смотрит только на звук, поэтому похожий звук от другого события тоже сработает.", SoundEventRules.Threshold, buttons: false),
        Events("sound-confirm", "Звук и кнопки вместе", "То же, но звук засчитывается, только если перед ним нажата его кнопка.",
            "Например, звон после R2 значит, что поглощение удалось. Ложных срабатываний меньше, поэтому и порог для таких звуков ниже. Звуки без кнопки работают как обычно.", SoundEventRules.Threshold, buttons: true),

        new("dash", Kind.Haptic, "Во время игры", "Рывок", "Толчок в ту сторону, куда ведёшь стик, в момент нажатия.",
            "Работает от кнопки, а не от звука, поэтому не отстаёт. Программа не знает, случился ли рывок в игре: если на него не хватило сил, толчок всё равно придёт.",
            [Power(0.7f), Choice("button", "Кнопка рывка", 0, "R1", "Круг", "Крест", "L1"),
             Choice("still", "Если стик отпущен", 0, "Молчать", "Толкать по центру")],
            r =>
            {
                bool was = true;
                float since = 1, next = 0, way = 0;
                int left = 0;
                r.Voice = new GrainVoice((g, dt) =>
                {
                    var i = r.In;
                    since += dt;
                    bool now = i.Buttons.HasFlag(r.Int("button") switch { 1 => PadButtons.Circle, 2 => PadButtons.Cross, 3 => PadButtons.L1, _ => PadButtons.R1 });
                    // Без стика ту же кнопку жмут в меню и в разговоре.
                    bool moving = Sq(i.LeftX) + Sq(i.LeftY) > 0.06f || r.Int("still") == 1;
                    if (now && !was && since > 0.25f && moving)
                    {
                        (since, next, left) = (0, 0.02f, 4);
                        way = Math.Abs(i.LeftX) < 0.25f ? 0 : Math.Clamp(i.LeftX, -1, 1);
                        g.Hit(62, r["power"], 26, way);
                    }
                    was = now;
                    // Лёгкий шлейф догоняет толчок с другой стороны.
                    if (left == 0 || (next -= dt) > 0) return;
                    g.Tap(170 + 25 * left, r["power"] * 0.1f * left, 3, way * (1 - left * 0.4f));
                    (left, next) = (left - 1, 0.025f);
                });
                return () => { };
            }),
        Scene("click-pull", "Во время игры", "Щелчок и натяжение", "L2: чёткий щелчок, для навыка. R2: тянется туго, а при удержании дрожит.",
            "Щелчок L2 стоит в начале хода, поближе к моменту, когда игра засчитывает нажатие. Дрожь R2 зависит только от удержания: программа не знает, сработало ли действие в игре.",
            [Force(5, "click", "Щелчок L2"), Force(5, "pull", "Тугость R2"), Force(3, "hum", "Дрожь R2"), Hz(30, 60, "Частота дрожи")],
            ["L2", "R2"], r =>
            {
                float held = 0;
                return () =>
                {
                    held = r.In.R2 > 0.5f ? held + r.Dt : 0;
                    r.F.L2 = TriggerEffect.Weapon(2, 3, r.Int("click"));
                    r.F.R2 = held > 0.15f && r.Int("hum") > 0
                        ? TriggerEffect.Vibration(2, r.Int("hum"), r.Int("hz"))
                        : TriggerEffect.Slope(1, 7, 1, Math.Max(1, r.Int("pull")));
                };
            }),

        // ── Точная хаптика ──
        Haptic("hd-tone", "Чистый тон", "Синусоида: выбери частоту и сторону.",
            "В каналы 3-4 уходит обычный звук. Частота и громкость независимы, у обычной вибрации так нельзя.",
            [Hz(80, 400), Power(0.5f), Level("pan", "Лево / право", 0, "слева", "справа", -1, 1, 0.1f)],
            r => new ToneVoice(_ => { var (l, rr) = GrainVoice.Pan(r["pan"]); return (r["hz"], r["power"] * l, r["power"] * rr); })),
        Haptic("hd-sweep", "Качание частоты", "От низкого гула до писка и обратно.", "Помогает найти частоты, которые рука чувствует лучше всего.",
            [new("low", "От", 10, 200, 30, 5, "Гц"), new("high", "До", 50, 500, 300, 10, "Гц"), new("period", "Период", 1, 10, 4, 0.5f, "с"), Power(0.5f)],
            r => new ToneVoice(t =>
            {
                float k = 0.5f - 0.5f * MathF.Cos(t * MathF.Tau / r["period"]);
                return (r["low"] + (r["high"] - r["low"]) * k, r["power"], r["power"]);
            })),
        Haptic("hd-rain", "Дождь", "Отдельные капли разного размера и места.",
            "Каждая капля это затухающая волна. Мелкие капли выше по частоте и короче, крупные ниже и длиннее.",
            [new("rate", "Капель в секунду", 1, 150, 30), Level("size", "Размер капель", 0.35f, "мелкие", "крупные", hint: "Крупные капли бьют ниже и дольше."), Power(0.6f)],
            r => new GrainVoice((g, dt) =>
            {
                if (!Chance(g.Rng, r["rate"], dt)) return;
                float size = Math.Clamp(r["size"] + N(g.Rng, -0.3f, 0.3f), 0, 1);
                g.Hit(350 - 260 * size, r["power"] * (0.25f + 0.75f * size), 5 + 25 * size, N(g.Rng, -1, 1));
            })),
        Haptic("hd-rain-touch", "Дождь по тачпаду", "Мелкие капли по центру, без толчков в ладони.",
            "Мотора под тачпадом нет. Обе рукоятки получают почти одинаковый короткий высокий щелчок, и он ощущается посередине. Низких частот нет, поэтому большого гула тоже нет.",
            [new("rate", "Капель в секунду", 1, 150, 28), new("hz", "Звонкость", 120, 450, 260, 10, "Гц", Low: "глухо", High: "звонко"),
             new("cycles", "Длина капли", 1, 6, 2, 1, "волн"), Level("width", "Разброс от центра", 0.2f, "по центру", "по сторонам", hint: "Насколько капли расходятся к рукояткам."), Power(0.45f)],
            r => new GrainVoice((g, dt) =>
            {
                if (!Chance(g.Rng, r["rate"], dt)) return;
                float size = MathF.Pow(g.Rng.NextSingle(), 2); // мелких капель много, крупных мало
                g.Tap(r["hz"] * N(g.Rng, 0.8f, 1.25f), r["power"] * (0.25f + 0.75f * size), r.Int("cycles"), r["width"] * N(g.Rng, -1, 1));
            })),
        Haptic("hd-heart", "Сердце", "Мягкий глухой стук.", "Две волны по 50 и 60 Гц. Сравни с тем же эффектом на обычных моторах.",
            [new("bpm", "Пульс", 40, 180, 70, 1, "уд/мин"), Power(0.9f)],
            r =>
            {
                float t = 1;
                bool second = false;
                return new GrainVoice((g, dt) =>
                {
                    t += dt;
                    float period = 60 / r["bpm"];
                    if (t >= period) { t = 0; second = true; g.Hit(50, r["power"], 45, 0); }
                    else if (second && t > Math.Min(0.18f, period * 0.35f)) { second = false; g.Hit(60, r["power"] * 0.6f, 35, 0); }
                });
            }),
        Haptic("hd-steps", "Шаги по поверхности", "Трава, металл, снег или гравий.",
            "Один и тот же шаг собирается из разных зёрен: металл звенит, снег хрустит серией, трава шуршит.",
            [Choice("surface", "Поверхность", 1, "Трава", "Металл", "Снег", "Гравий"), new("rate", "Шагов в секунду", 0.5f, 5, 1.8f, 0.1f), Power(0.8f)],
            r =>
            {
                float t = 1, side = 1;
                return new GrainVoice((g, dt) =>
                {
                    t += dt;
                    int s = r.Int("surface");
                    float p = r["power"];
                    if (t >= 1 / r["rate"])
                    {
                        t = 0;
                        side = -side;
                        g.Hit(s == 1 ? 90 : 55, p * (s == 0 ? 0.4f : 0.8f), s == 1 ? 15 : 25, side * 0.8f);
                        if (s == 1) g.Hit(320, p * 0.5f, 70, side * 0.8f);
                    }
                    float length = s switch { 0 => 0.08f, 2 => 0.2f, 3 => 0.12f, _ => 0 };
                    float rate = s switch { 0 => 200, 2 => 160, 3 => 90, _ => 0 };
                    if (t < length && Chance(g.Rng, rate, dt))
                        g.Hit(N(g.Rng, 150, 380), p * (s == 0 ? 0.15f : 0.4f) * N(g.Rng, 0.4f, 1), s == 3 ? 9 : 4, side * 0.8f);
                });
            }),
        Haptic("hd-texture", "Поверхность под стиком", "Веди стик: чувствуешь фактуру под этой рукой.",
            "Зёрна появляются по пройденному стиком пути, а не по времени. Левый стик отвечает за левую руку, правый за правую.",
            [new("density", "Плотность", 2, 40, 14), new("hz", "Звонкость", 60, 400, 220, 10, "Гц", Low: "глухо", High: "звонко"), Power(0.6f)],
            r =>
            {
                InputState prev = r.In;
                float a = 0, b = 0;
                return new GrainVoice((g, _) =>
                {
                    var now = r.In;
                    a += MathF.Sqrt(Sq(now.LeftX - prev.LeftX) + Sq(now.LeftY - prev.LeftY)) * r["density"];
                    b += MathF.Sqrt(Sq(now.RightX - prev.RightX) + Sq(now.RightY - prev.RightY)) * r["density"];
                    prev = now;
                    if (a >= 1) { a %= 1; g.Hit(r["hz"], r["power"], 6, -1); }
                    if (b >= 1) { b %= 1; g.Hit(r["hz"], r["power"], 6, 1); }
                });
            }),
        Haptic("hd-ball", "Шарик внутри", "Наклоняй геймпад: шарик катится и бьётся о стенки.",
            "Акселерометр даёт наклон, программа считает положение шарика и переносит вибрацию в ту же сторону.",
            [Power(0.8f), Level("bounce", "Упругость", 0.45f, "без отскока", "сильный отскок", 0, 0.9f, hint: "Как сильно шарик отскакивает от стенки."), Choice("flip", "Направление", 0, "Обычное", "Наоборот")],
            r =>
            {
                float x = 0, v = 0, path = 0;
                return new GrainVoice((g, dt) =>
                {
                    v += (r.Int("flip") == 0 ? -1 : 1) * r.In.AccelX * 9 * dt;
                    v *= 1 - 0.4f * dt;
                    x += v * dt;
                    path += Math.Abs(v * dt) * 14;
                    if (path >= 1) { path %= 1; g.Hit(120, r["power"] * Math.Min(0.35f, 0.08f + Math.Abs(v) * 0.1f), 8, x); }
                    if (Math.Abs(x) < 1) return;
                    x = Math.Sign(x);
                    if (Math.Abs(v) > 0.3f) g.Hit(75, r["power"] * Math.Min(1, Math.Abs(v) * 0.4f), 30, x);
                    v *= -r["bounce"];
                });
            }),
        Haptic("hd-radar", "Радар", "Пульс облетает вокруг рук.", "Короткие тоны, у каждого следующего своя сторона.",
            [new("period", "Оборот", 0.5f, 6, 2, 0.1f, "с"), new("rate", "Импульсов в секунду", 2, 30, 12), Power(0.6f)],
            r =>
            {
                float t = 0;
                return new GrainVoice((g, dt) =>
                {
                    t += dt;
                    if (t < 1 / r["rate"]) return;
                    t = 0;
                    g.Hit(180, r["power"], 20, MathF.Sin(g.Time * MathF.Tau / r["period"]));
                });
            }),
        Haptic("hd-boom", "Взрыв", "Удар, низкий раскат и осколки. Срабатывает один раз.", "Три слоя: тон 45 Гц, затухающий гул и редкие высокие щелчки в конце.",
            [Power(1)],
            r => new GrainVoice((g, dt) =>
            {
                float t = g.Time, p = r["power"];
                if (t == 0) { g.Hit(45, p, 250, 0); g.Hit(130, p * 0.6f, 40, 0); }
                if (Chance(g.Rng, 120 * MathF.Exp(-t * 3), dt)) g.Hit(N(g.Rng, 40, 110), p * 0.4f * MathF.Exp(-t * 2), 25, N(g.Rng, -1, 1));
                if (t > 0.4f && Chance(g.Rng, 14 * MathF.Exp(-t), dt)) g.Hit(N(g.Rng, 250, 380), p * 0.35f, 5, N(g.Rng, -1, 1));
                if (t > 2.2f) g.Done = true;
            })),

        // ── Свет ──
        Light("light", "Цвет лайтбара", "Любой цвет.", "Три байта RGB. Яркость задаётся ими же.",
            [new("r", "Красный", 0, 255, 255), new("g", "Зелёный", 0, 255, 80), new("b", "Синий", 0, 255, 0)], "lightbar",
            r => () => r.F.Light = new((byte)r.Int("r"), (byte)r.Int("g"), (byte)r.Int("b"))),
        Light("rainbow", "Радуга", "Плавная смена цветов.", "Своих анимаций у прошивки нет: программа отправляет новый цвет на каждом шаге.",
            [new("period", "Период", 1, 20, 6, 0.5f, "с")], "lightbar", r => () => r.F.Light = Hue(r.T / r["period"] % 1)),
        Light("health", "Здоровье", "От зелёного к красному, при малом запасе мигает.", "Пример индикатора: в игре значение придёт из сигнала.",
            [new("hp", "Здоровье", 0, 100, 60, 1, "%")], "lightbar", r => () =>
            {
                float hp = r["hp"] / 100;
                float blink = hp < 0.25f ? 0.5f + 0.5f * MathF.Sin(r.T * 12) : 1;
                r.F.Light = Hue(hp * 0.33f, blink);
            }),
        Light("police", "Мигалка", "Красный и синий.", "Цвет переключается по таймеру.",
            [new("rate", "Смен в секунду", 1, 12, 5)], "lightbar",
            r => () => r.F.Light = (int)(r.T * r["rate"]) % 2 == 0 ? new(255, 0, 0) : new(0, 0, 255)),
        Light("player", "Светодиоды игрока", "Шкала из пяти огоньков под тачпадом.", "Один байт, по биту на огонёк. Подходит для патронов или передачи.",
            [new("count", "Горит", 0, 5, 3, 1, "из 5")], "player", r => () => r.F.PlayerLeds = (byte)((1 << r.Int("count")) - 1)),
        Light("mic", "Кнопка микрофона", "Оранжевая подсветка.", "Единственный светодиод, который прошивка умеет пульсировать сама.",
            [Choice("mode", "Режим", 2, "Выключен", "Горит", "Пульсирует")], "mic", r => () => r.F.MicLed = (byte)r.Int("mode")),
    ];

    private static float Sq(float x) => x * x;

    private static void Point(Run r, int where, float power, int hz)
    {
        r.F.Motors(where == 2 ? power : 0, where == 3 ? power : 0);
        var e = TriggerEffect.Vibration(0, Math.Max(1, (int)MathF.Round(power * 8)), hz);
        if (where == 0) r.F.L2 = e;
        if (where == 1) r.F.R2 = e;
    }
}
