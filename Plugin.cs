using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.DutyState;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using SentinelCore.UI;
using SentinelCore.Diagnostics;
using static SentinelCore.UI.Obsidian;

namespace SentinelFarms;

public sealed class Settings : SentinelPreferences
{
    public Dictionary<string, Journal> Characters { get; set; } = [];
    internal Journal Open(ulong id)
    {
        ArgumentOutOfRangeException.ThrowIfZero(id);
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"SentinelFarms/{id:X16}")));
        if (!Characters.TryGetValue(key, out var j) || j == null) Characters[key] = j = new Journal();
        return j;
    }
}

public sealed class Plugin : IDalamudPlugin
{
    private readonly Feature feature;
    private readonly SentinelHost host;
    public Plugin(IDalamudPluginInterface pi, ICommandManager commands, IFramework framework,
        IClientState client, IPlayerState player, IDutyState duty, IGameInventory inventory, IDataManager data, IChatGui chat)
    {
        var settings = pi.GetPluginConfig() as Settings ?? new();
        feature = new(settings, () => pi.SavePluginConfig(settings), framework, client, player, duty, inventory, pi, data, chat);
        try
        {
            host = new SentinelHost(pi, commands, "SentinelFarms", "Sentinel Farms", "/sfarms",
                settings, feature.SaveSoon, feature.Pages, feature.Draw, feature.ExtraDraw, feature.Command, feature.Summary);
        }
        catch { feature.Dispose(); throw; }
    }
    public void Dispose() { try { host.Dispose(); } finally { feature.Dispose(); } }
}

internal sealed partial class Feature : IDisposable
{
    private readonly Settings settings;
    private readonly SentinelSignals? diagnostics;
    private readonly Action save;
    private readonly IFramework? framework;
    private readonly IClientState? client;
    private readonly IPlayerState? player;
    private readonly IDutyState? duty;
    private readonly IGameInventory? inventory;
    private readonly IDisposable? connection;
    private ulong character;
    private long saveAt, tickAt, noticeUntil;
    private bool saveFailed, disposed;
    private string notice = "", summary = "Waiting for character";
    internal Journal? Book { get; private set; }
    internal Func<DateTimeOffset> Clock = () => DateTimeOffset.UtcNow;

    internal Feature(Settings options, Action persist, IFramework? framework = null, IClientState? client = null,
        IPlayerState? player = null, IDutyState? duty = null, IGameInventory? inventory = null,
        IDalamudPluginInterface? pi = null, IDataManager? data = null, IChatGui? chat = null)
    {
        settings = options;
        if (pi != null) diagnostics = new SentinelSignals(pi, SignalSource.Farms);
        save = persist;
        this.framework = framework;
        this.client = client;
        this.player = player;
        this.duty = duty;
        this.inventory = inventory;
        this.data = data;
        this.chat = chat;
        if (client != null) client.Logout += Logout;
        if (framework != null) framework.Update += Update;
        connection = Connect(pi);
    }

    internal void SelectCharacter(ulong id)
    {
        if (id == character) return;
        Flush();
        character = id;
        Book = id == 0 ? null : settings.Open(id);
        notice = "";
        tickAt = 0;
        Fresh();
        Refresh();
    }
    private void Logout(int type, int code) => SelectCharacter(0);
    private ulong Current => client?.IsLoggedIn == true && player?.IsLoaded == true ? player.ContentId : 0;
    private bool Live => !disposed && character != 0 && character == Current;
    private void Update(IFramework framework)
    {
        if (disposed) return;
        long ms = Environment.TickCount64;
        var id = Current;
        if (id != character) SelectCharacter(id);
        if (cleared != null && (bagsChanged || linksChanged) && Book?.Active is { } session)
            Evidence(session);
        if (Book != null && ms >= tickAt)
        {
            tickAt = ms + 1000;
            Tick(Book);
        }
        if (saveAt != 0 && ms >= saveAt) Flush();
    }
    private void Refresh() => Volatile.Write(ref summary, Book == null ? "Waiting for character" : Describe(Book));
    public string Summary() => Volatile.Read(ref summary);
    public void SaveSoon()
    {
        if (saveAt == 0) saveAt = Environment.TickCount64 + 500;
    }
    private void Flush()
    {
        if (saveAt == 0) return;
        try { save(); saveAt = 0; saveFailed = false; }
        catch
        {
            if (!saveFailed) diagnostics?.Emit(SignalKind.Error);
            saveAt = Environment.TickCount64 + 7000;
            saveFailed = true;
        }
    }
    private void Changed(string note = "")
    {
        computed=null;
        lifetime = null;
        Refresh();
        SaveSoon();
        if (note.Length != 0) Tell(note);
    }
    private void Tell(string message) { notice = message; noticeUntil = Environment.TickCount64 + 4500; }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (framework != null) framework.Update -= Update;
        if (client != null) client.Logout -= Logout;
        connection?.Dispose();
        Disconnect();
        Flush();
        diagnostics?.Dispose();
    }

    public void Draw(int page, ObsidianCanvas c)
    {
        if(ipc!=null && PlanningPort.Private(ipc)) {Heading(c,"Privacy mode","Farm details hidden.");End(c,135);return;}
        if (Book == null || (player != null && !Live))
        {
            c.Text("Waiting for character", 4, 38, 34, c.Width - 8, Ink, true);
            c.Text("Log in to open this character’s records.", 4, 90, 22, c.Width - 8, Silver);
            End(c, 148);
            return;
        }
        if (saveFailed || (notice.Length > 0 && Environment.TickCount64 < noticeUntil))
        {
            c.Text(saveFailed ? "Save failed. Retrying shortly." : notice, 5, 21, 21, c.Width - 10, saveFailed ? Danger : Mint);
            c = c.At(0, 44, c.Width, c.Height - 44);
        }
        ImGui.PushID(character.GetHashCode());
        try { Page(page, c, Book); }
        finally { ImGui.PopID(); }
    }

    private static void End(ObsidianCanvas c, float y) => c.At(0, 0, c.Width, y + 12).Finish();
    private static void Heading(ObsidianCanvas c, string title, string subtitle, float reserved = 0)
    {
        c.Text(title, 4, 32, 34, c.Width - reserved - 10, Ink, true);
        c.Text(subtitle, 5, 77, 20, c.Width - 10, Silver);
    }
    private static void Metric(ObsidianCanvas c, float y, int i, string label, string value, uint color = Mint)
    {
        float w = (c.Width - 24) / 3, x = i * (w + 12);
        c.Fill(x, y, w, 105, Panel, 12);
        c.Edge(x, y, w, 105, Rule, 12);
        c.Text(label, x + 17, y + 28, 18, w - 34, Silver);
        c.Text(value, x + 17, y + 70, 31, w - 34, color, true);
    }
    private static ObsidianCanvas Card(ObsidianCanvas c, float y, float h, string title, ObsidianIcon icon)
    {
        var box = c.At(0, y, c.Width, h);
        box.Card(title, icon);
        return box;
    }
    private static void Field(ObsidianCanvas c, float y, string title, Action editor)
    {
        var w = Math.Min(260, c.Width * .36f);
        c.Text(title, 18, y + 21, 20, w - 25, Silver);
        c.Cursor(w, y + Math.Max(1, (42 - ImGui.GetFrameHeight() / c.Scale) / 2));
        ImGui.SetNextItemWidth((c.Width - w - 18) * c.Scale);
        ImGui.PushID(title);
        try { editor(); } finally { ImGui.PopID(); }
    }
    private static string Clean(string s, int limit = 64) =>
        string.Concat(s.Trim().Where(c => !char.IsControl(c))).Replace("##", "＃＃") is var v && v.Length > limit ?
        v[..(char.IsHighSurrogate(v[limit - 1]) ? limit - 1 : limit)] : v;
    private static void Line(ObsidianCanvas c, float y, string label, string value, uint tint = Mint)
    {
        float mid = c.Width * .49f;
        c.Text(label, 20, y, 21, mid - 24);
        c.Text(value, mid, y, 21, c.Width - mid - 19, tint, align: 1);
    }
    private static void Pager(ObsidianCanvas c, float y, ref int offset, int n, int size)
    {
        offset = Math.Clamp(offset, 0, Math.Max(0, (n - 1) / size * size));
        if (n <= size) return;
        if (offset > 0 && c.Button("prev", "Previous", 0, y, 138, 43)) offset -= size;
        c.Text($"{offset + 1}–{Math.Min(n, offset + size)} of {n}", 145, y + 21, 20, c.Width - 290, Silver, align: .5f);
        if (offset + size < n && c.Button("next", "Next", c.Width - 138, y, 138, 43)) offset += size;
    }
}
