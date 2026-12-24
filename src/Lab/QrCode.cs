using System.Text;

namespace Lab;

/// <summary>
/// QR-код для короткой ссылки: версия 4 (33 на 33), уровень L, байты, маска 0. Помещается 78 байт.
/// Свой, чтобы не тянуть библиотеку ради одной картинки.
/// </summary>
public static class QrCode
{
    public const int Size = 33, MaxBytes = 78;
    private const int Data = 80, Check = 20;

    /// <summary>true = чёрная клетка, [строка, столбец].</summary>
    public static bool[,] Encode(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        if (bytes.Length > MaxBytes) throw new ArgumentException("Слишком длинная ссылка для QR-кода");
        var cells = new bool[Size, Size];
        var used = new bool[Size, Size]; // служебные клетки, данные их обходят
        void Set(int r, int c, bool on) { cells[r, c] = on; used[r, c] = true; }

        // Три больших квадрата с белой рамкой, маленький квадрат и две пунктирные линейки.
        foreach (var (top, left) in new[] { (0, 0), (0, Size - 7), (Size - 7, 0) })
            for (int r = -1; r <= 7; r++)
                for (int c = -1; c <= 7; c++)
                    if (top + r is >= 0 and < Size && left + c is >= 0 and < Size)
                    {
                        int ring = Math.Max(Math.Abs(r - 3), Math.Abs(c - 3));
                        Set(top + r, left + c, ring is 0 or 1 or 3);
                    }
        for (int r = -2; r <= 2; r++)
            for (int c = -2; c <= 2; c++) Set(26 + r, 26 + c, Math.Max(Math.Abs(r), Math.Abs(c)) != 1);
        for (int i = 8; i < Size - 8; i++) { Set(6, i, i % 2 == 0); Set(i, 6, i % 2 == 0); }

        const int format = 0b111011111000100; // уровень L и маска 0, уже с проверочными битами
        for (int i = 0; i < 15; i++)
        {
            bool on = (format >> (14 - i) & 1) != 0;
            var (r, c) = i < 6 ? (8, i) : i == 6 ? (8, 7) : i == 7 ? (8, 8) : i == 8 ? (7, 8) : (14 - i, 8);
            Set(r, c, on);
            if (i < 7) Set(Size - 1 - i, 8, on); else Set(8, Size - 15 + i, on);
        }
        Set(Size - 8, 8, true);

        // Данные идут змейкой снизу вверх и обратно, по два столбца справа налево.
        var data = Payload(bytes);
        var all = data.Concat(ErrorCorrection(data, Check)).ToArray();
        int bit = 0;
        bool up = true;
        for (int right = Size - 1; right > 0; right -= 2, up = !up)
        {
            if (right == 6) right--; // столбец линейки
            for (int step = 0; step < Size; step++)
                for (int c = right; c >= right - 1; c--)
                {
                    int r = up ? Size - 1 - step : step;
                    if (used[r, c]) continue;
                    bool on = bit < all.Length * 8 && (all[bit / 8] >> (7 - bit % 8) & 1) != 0;
                    bit++;
                    cells[r, c] = on ^ (r + c) % 2 == 0;
                }
        }
        return cells;
    }

    /// <summary>Чёрные клетки одной строкой для path в SVG.</summary>
    public static string SvgPath(string text)
    {
        var cells = Encode(text);
        var path = new StringBuilder();
        for (int r = 0; r < Size; r++)
            for (int c = 0; c < Size; c++)
                if (cells[r, c]) path.Append($"M{c} {r}h1v1h-1z");
        return path.ToString();
    }

    private static byte[] Payload(byte[] bytes)
    {
        // Режим «байты» 0100, длина 8 бит, сами байты и четыре нуля в конце. Всё сдвинуто на полбайта.
        var p = new byte[Data];
        p[0] = (byte)(0x40 | bytes.Length >> 4);
        p[1] = (byte)(bytes.Length << 4);
        for (int i = 0; i < bytes.Length; i++)
        {
            p[i + 1] |= (byte)(bytes[i] >> 4);
            p[i + 2] = (byte)(bytes[i] << 4);
        }
        for (int i = bytes.Length + 2, k = 0; i < Data; i++, k++) p[i] = (byte)(k % 2 == 0 ? 0xEC : 0x11);
        return p;
    }

    /// <summary>Код Рида-Соломона над GF(256) с многочленом 0x11D.</summary>
    public static byte[] ErrorCorrection(byte[] data, int count)
    {
        static byte Mul(int a, int b)
        {
            int p = 0;
            for (; b > 0; b >>= 1) { if ((b & 1) != 0) p ^= a; a <<= 1; if (a > 255) a ^= 0x11D; }
            return (byte)p;
        }
        var generator = new byte[count]; // без старшего коэффициента, он всегда 1
        generator[^1] = 1;
        byte root = 1;
        for (int i = 0; i < count; i++, root = Mul(root, 2))
            for (int j = 0; j < count; j++)
                generator[j] = (byte)(Mul(generator[j], root) ^ (j + 1 < count ? generator[j + 1] : 0));
        var rest = new byte[count];
        foreach (var b in data)
        {
            byte lead = (byte)(b ^ rest[0]);
            Array.Copy(rest, 1, rest, 0, count - 1);
            rest[^1] = 0;
            for (int j = 0; j < count; j++) rest[j] ^= Mul(generator[j], lead);
        }
        return rest;
    }
}
