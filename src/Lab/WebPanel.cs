using System.Text.Json;
using System.Text.Json.Serialization;
using DualSense;

namespace Lab;

/// <summary>Локальный сервер панели. Доступен только с этого компьютера.</summary>
public static class WebPanel
{
    public static WebApplication Build(Engine engine, ProfileManager profiles)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls(AppInfo.Url);
        builder.Configuration["AllowedHosts"] = "127.0.0.1"; // чужой сайт не сможет выдать себя за панель
        builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(2));
        builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        var app = builder.Build();
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        app.MapGet("/", () => Results.Stream(typeof(WebPanel).Assembly.GetManifestResourceStream("index.html")!, "text/html; charset=utf-8"));

        app.MapGet("/api/effects", () => Catalog.All.Select(e => new
        {
            e.Id, Kind = e.Kind.ToString(), e.Group, e.Name, e.Summary, e.How, e.Params, e.DefaultSide,
        }));
        app.MapPost("/api/start", (StartRequest q) =>
            engine.Start(q.Id, q.Side, q.Values) is { } error ? Results.BadRequest(new { error }) : Results.Ok(new { }));
        app.MapPost("/api/values", (StartRequest q) => { engine.Update(q.Id, q.Values ?? []); return Results.Ok(new { }); });
        app.MapPost("/api/stop", (StopRequest q) => { engine.Stop(q.Id); return Results.Ok(new { }); });

        app.MapPost("/api/pad", (PadRequest q) =>
            !Enum.TryParse<PadType>(q.Type, out var type) || !Enum.IsDefined(type) ? Results.BadRequest(new { error = "Нет такого геймпада" })
            : Reply(profiles.SelectPad(type)));

        app.MapGet("/api/profiles", () => profiles.List());
        app.MapGet("/api/targets", () => new { pad = Mapper.PadTargets, keys = Mapper.KeyTargets });
        app.MapPost("/api/profiles/control", (ControlRequest q) => Reply(profiles.SetControl(q.Id, q.Control, q.Label, q.Target)));
        app.MapGet("/api/windows", () => ProfileManager.Windows());
        app.MapPost("/api/profiles/activate", (ProfileRequest q) => Reply(profiles.Activate(q.Id)));
        app.MapPost("/api/profiles/create", (ProfileRequest q) => Reply(profiles.Create(q.Name)));
        app.MapPost("/api/profiles/save", (ProfileRequest q) => Reply(profiles.Save(q.Id ?? "")));
        app.MapPost("/api/profiles/edit", (ProfileRequest q) => Reply(profiles.Edit(q.Id ?? "", q.Name, q.Process)));
        app.MapPost("/api/profiles/delete", (ProfileRequest q) => Reply(profiles.Delete(q.Id ?? "")));
        app.MapPost("/api/profiles/safe", (ProfileRequest q) => Reply(profiles.SetSafe(q.Id ?? "", q.On)));
        app.MapPost("/api/profiles/auto", (ProfileRequest q) => Reply(profiles.SetAuto(q.On)));

        app.MapPost("/api/games/toggle", (ProfileRequest q) => Reply(profiles.SetGame(q.Id ?? "", q.On)));
        app.MapPost("/api/games/reset", (ProfileRequest q) => Reply(profiles.ResetGame(q.Id ?? "")));
        app.MapPost("/api/games/folder", (ProfileRequest _) =>
        {
            Directory.CreateDirectory(profiles.GamesFolder);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(profiles.GamesFolder) { UseShellExecute = true });
            return Results.Ok(new { });
        });

        // Живое состояние для панели, около 30 раз в секунду.
        app.MapGet("/api/live", async (HttpContext http) =>
        {
            http.Response.ContentType = "text/event-stream";
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted, app.Lifetime.ApplicationStopping);
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    var o = engine.Output;
                    var i = engine.Device.Input;
                    var state = new
                    {
                        connected = engine.Device.Connected,
                        status = engine.Device.Status,
                        haptics = new { ok = engine.Haptics.Available, status = engine.Haptics.Status, left = engine.Haptics.LevelLeft, right = engine.Haptics.LevelRight },
                        pad = new { type = engine.Pad.Type.ToString(), status = engine.Pad.Status, left = engine.Pad.RumbleLeft, right = engine.Pad.RumbleRight },
                        input = new { buttons = i.Buttons == 0 ? "" : i.Buttons.ToString(), l2 = i.L2, r2 = i.R2, l2Phase = i.L2Phase, r2Phase = i.R2Phase },
                        output = new
                        {
                            l2 = Convert.ToHexString(o.L2.Bytes), r2 = Convert.ToHexString(o.R2.Bytes),
                            rumble = o.RumbleMode, left = o.MotorLeft, right = o.MotorRight,
                            light = $"#{o.Light.R:x2}{o.Light.G:x2}{o.Light.B:x2}", player = o.PlayerLeds, mic = o.MicLed,
                        },
                        controls = engine.Mapper.Active,
                        active = engine.Snapshot(),
                        profiles = profiles.State(),
                    };
                    await http.Response.WriteAsync("data: " + JsonSerializer.Serialize(state, json) + "\n\n", stop.Token);
                    await http.Response.Body.FlushAsync(stop.Token);
                    await Task.Delay(33, stop.Token);
                }
            }
            catch (OperationCanceledException) { }
        });

        return app;
    }

    private static IResult Reply(string? error) => error is null ? Results.Ok(new { }) : Results.BadRequest(new { error });

    private record StartRequest(string Id, string? Side, Dictionary<string, float>? Values);
    private record StopRequest(string? Id);
    private record PadRequest(string Type);
    private record ControlRequest(string Id, string Control, string? Label, string? Target);
    private record ProfileRequest(string? Id, string? Name, string? Process, bool On);
}
