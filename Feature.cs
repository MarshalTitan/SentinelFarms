using SentinelCore.Diagnostics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.DutyState;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelFarms;

internal sealed partial class Feature
{
    public ObsidianPage[] Pages { get; } =
    [
        new(0,"Session",ObsidianIcon.Target), new(1,"Run log",ObsidianIcon.List),
        new(2,"Exchange",ObsidianIcon.Bag), new(3,"History",ObsidianIcon.History,true),
        new(4,"Companions",ObsidianIcon.Layers)
    ];
    private readonly IDataManager? data;
    private readonly Attempt attempt = new();
    private static readonly string[] Results = ["Unreviewed", "Did not drop", "Seen, winner unknown", "Another player won", "I received it"];
    private int offset, history, result, gained, seconds, cost, yield, held, row, target;
    private string winner = "", loot = "", reward = "";
    private bool confirm, hasGain, showOlder, custom;
    private Run? selected;
    private Session? past;
    private Lifetime? lifetime;

    private IDisposable? Connect(IDalamudPluginInterface? pi)
    {
        ipc = pi;
        if(pi!=null) Register(pi);
        if (ipc != null) ipc.ActivePluginsChanged += InvalidateCompanions;
        if (duty != null)
        {
            duty.DutyStarted += Begin;
            duty.DutyRecommenced += Begin;
            duty.DutyWiped += Wipe;
            duty.DutyCompleted += Finish;
        }
        if (client != null) client.TerritoryChanged += Exit;
        if (inventory != null) inventory.InventoryChangedRaw += InventoryChanged;
        if (chat != null) chat.ChatMessage += LootNotice;
        return null;
    }
    private void Disconnect()
    {
        Unregister();
        if (ipc != null) ipc.ActivePluginsChanged -= InvalidateCompanions;
        cards = null;
        if (duty != null)
        {
            duty.DutyStarted -= Begin;
            duty.DutyRecommenced -= Begin;
            duty.DutyWiped -= Wipe;
            duty.DutyCompleted -= Finish;
        }
        if (client != null) client.TerritoryChanged -= Exit;
        if (inventory != null) inventory.InventoryChangedRaw -= InventoryChanged;
        if (chat != null) chat.ChatMessage -= LootNotice;
        StopEvidence();
    }
    private void Exit(uint _) { attempt.Reset(); StopEvidence(); }
    private string Name(uint id)
    {
        try { return data?.GetExcelSheet<ContentFinderCondition>().GetRowOrDefault(id)?.Name.ExtractText() ?? ""; }
        catch { return ""; }
    }
    private void Begin(IDutyStateEventArgs e)
    {
        if (!Live || Book?.Active is not { } s) return;
        var id = e.ContentFinderCondition.RowId;
        if (id == 0) return;
        var running = attempt.Running;
        attempt.Start(s, id, Name(id), Environment.TickCount64);
        if (!attempt.Running) { StopEvidence(); return; }
        if (!running) { OpenEvidence(); diagnostics?.Emit(SignalKind.Started); }
        Changed();
    }
    private void Wipe(IDutyStateEventArgs e)
    {
        if (Live && Book?.Active is { } s && attempt.Wipe(s, e.ContentFinderCondition.RowId))
        { StopEvidence(); diagnostics?.Emit(SignalKind.Warning); Changed(); }
    }
    private void Finish(IDutyStateEventArgs e)
    {
        if (!Live || Book?.Active is not { } s) return;
        var id = e.ContentFinderCondition.RowId;
        // A late join can clear before the first one-second duty check.
        if (attempt.CanAttach && attempt.Join(s, id, Name(id))) OpenEvidence();
        var now = Environment.TickCount64;
        if (!attempt.Finish(s, id, now, Clock())) return;
        completedAt = now;
        cleared = s.Runs[^1];
        bagsChanged = true;
        Evidence(s);
        offset = 0;
        diagnostics?.Emit(SignalKind.DutyCompleted);
        Changed("Clear recorded. Confirm your drops in Run log.");
    }
    private void Attach()
    {
        if (!attempt.CanAttach || !Live || Book?.Active is not { } s || duty?.IsDutyStarted != true) return;
        var id = duty.ContentFinderCondition.RowId;
        if (id == 0 || (s.Duty != 0 && s.Duty != id)) return;
        if (attempt.Join(s, id, Name(id))) { OpenEvidence(); diagnostics?.Emit(SignalKind.Started); Changed(); }
    }
    private void Fresh()
    {
        attempt.Reset();
        StopEvidence();
        cards = null;
        lifetime = null;
        computed=null; performance=null; other=null; refreshPartner=0;
        target = 0;
        selected = null; past = null; confirm = showOlder = custom = false; offset = history = 0;
        reward = winner = loot = "";
        InitExchange(Book?.Active?.Exchange);
        Attach();
    }
    private void InitExchange(Exchange? e)
    { cost = e?.Cost ?? 0; yield = e?.Yield ?? 0; row = e?.ItemId ?? 0; held = e?.Stock ?? 0; }
    private void Tick(Journal j)
    {
        if (j.Active is not { } s) return;
        Attach();
        Evidence(s);
    }
    public void ExtraDraw() { }
    public bool Command(string args)
    {
        performance=args.Trim().Equals("efficiency",StringComparison.OrdinalIgnoreCase)?Book?.Active:null;
        computed=null;
        settings.Page = args.Trim().ToLowerInvariant() switch
        {
            "session" or "efficiency" => 0, "runs" => 1, "exchange" => 2, "history" => 3, "companions" => 4,
            _ => settings.Page
        };
        SaveSoon();
        return false;
    }
    // Never publish a user-entered reward label, duty name or winner to the card.
    internal string Describe(Journal j)
    {
        if (j.Active is not {} s) return "No active farm";
        bool mount = s.RewardItemId > 0 ? Lookup((uint)s.RewardItemId).Mount
            : string.Equals(s.Reward, "Mount", StringComparison.OrdinalIgnoreCase);
        var token = s.Exchange.Stock is int stock
            ? (s.Exchange.Cost > 0 ? $"{stock}/{s.Exchange.Cost} tokens" : $"{stock} tokens")
            : s.Gained > 0 ? $"+{s.Gained} tokens earned" : "Token stock unknown";
        return $"Clears {s.Runs.Count} · Wipes {s.Wipes} · Drops {s.Seen}\n" +
            $"{(mount ? "Mounts" : "Rewards")} won {s.Won} · {token}";
    }
    private static string Time(double seconds) => seconds <= 0 ? "—" : $"{(int)Math.Round(seconds) / 60}:{(int)Math.Round(seconds) % 60:00}";
    private void Start(Journal j)
    {
        if (j.Active != null) return;
        var item = target > 0 ? Lookup((uint)target) : default;
        if (target < 0 || (target > 0 && item.Id == 0))
        { Tell("Check the reward item ID or use zero for name matching."); return; }
        j.Active = new Session
        {
            Started = Clock(), RewardItemId = target,
            Reward = !string.IsNullOrWhiteSpace(reward) ? Clean(reward) : target > 0 ? item.Name : "Mount"
        };
        Fresh(); settings.Page = 0; Changed();
    }
    private void Page(int page, ObsidianCanvas c, Journal j)
    {
        if (page!=0 && page!=3) performance=null;
        if (performance!=null && (page==0 && performance==j.Active || page==3 && performance!=j.Active))
        {ShowEfficiency(c,j,performance);return;}
        performance=null;
        if (page != 0) confirm = false;
        if (page is not (1 or 3) && showOlder) { showOlder = custom = false; selected = null; offset = 0; }
        if (page == 3) { History(c, j); return; }
        if (page == 4) { Companions(c, j.Active); return; }
        if (page == 1 && showOlder && past != null) { Log(c, past); return; }
        if (j.Active is not { } s)
        {
            Heading(c, "Start a farm", "Track one duty per session. Start before entering or join a run in progress.");
            var b = Card(c, 108, 349, "Target reward", ObsidianIcon.Star);
            Field(b, 80, "Mount or item", () => ImGui.InputText("##reward", ref reward, 65));
            Field(b, 135, "Reward item ID", () => ImGui.InputInt("##target", ref target, 0, 0));
            b.Text("Leave both blank or zero to detect any mount item.", 18, 205, 19, c.Width - 36, Silver);
            b.Text("Use an exact item name or item ID to narrow the search.", 18, 239, 19, c.Width - 36, Silver);
            if (b.Button("arm", "Start session", 18, 280, 214, 46, ObsidianIcon.Play, Mint)) Start(j);
            End(c, 479); return;
        }
        if (page == 1) { Log(c, s); return; }
        if (page == 2) { ExchangePage(c, s); return; }
        Heading(c, s.Title.Length == 0 ? "Waiting for a duty" : s.Title,
            $"{s.Reward}   ·   {(attempt.Running ? "In progress" : s.Duty == 0 ? "Armed for the next duty" : "Tracking this duty")}   ·   {s.Wipes} wipes", 188);
        if (c.Button("end", confirm ? "Confirm end" : "End session", c.Width - 178, 9, 176, 45, color: confirm ? Gold : Silver))
        {
            if (confirm) { j.Close(Clock()); diagnostics?.Emit(SignalKind.Stopped); Fresh(); Changed("Session closed."); return; }
            confirm = true;
        }
        Metric(c, 108, 0, "Clears", s.Runs.Count.ToString());
        Metric(c, 108, 1, "Drops seen", s.Seen.ToString(), Ink);
        Metric(c, 108, 2, "Won by you", s.Won.ToString(), Gold);
        var box = Card(c, 230, 216, "Clear times", ObsidianIcon.Clock);
        var times = s.Times;
        Line(box, 91, "Personal best", times.Length > 0 ? Time(times.Min()) : "No timed runs");
        Line(box, 137, "Average", times.Length > 0 ? Time(times.Average()) : "—", Silver);
        Line(box, 180, "Slowest", times.Length > 0 ? Time(times.Max()) : "—", Silver);
        box = Card(c, 462, 215, "Drop history", ObsidianIcon.Star);
        Line(box, 91, "Confirmed dry streak", $"{s.Streak} no drop · {s.WithoutWin} no win");
        Line(box, 134, "Known outcomes", $"{s.Reviewed} / {s.Runs.Count}", Silver);
        box.Meter(20, 177, box.Width - 40, s.Runs.Count > 0 ? (float)s.Reviewed / s.Runs.Count : 0, Mint);
        if (c.Button("review", "Review drops", 0, 698, 208, 46, ObsidianIcon.List, Mint))
        { showOlder = false; selected = null; settings.Page = 1; }
        if (c.Button("exchange", "Exchange", 221, 698, 168, 46, ObsidianIcon.Bag)) settings.Page = 2;
        if(c.Button("performance","Efficiency and party objectives",0,758,c.Width,45,ObsidianIcon.Clock,Mint)) {performance=s;computed=null;}
        End(c, 820);
    }

    private void Edit(Run? r)
    {
        custom = r == null;
        selected = r;
        result = (int)(r?.Result ?? Outcome.Unreviewed);
        winner = r?.Winner ?? ""; loot = r?.Loot ?? "";
        hasGain = r?.Gained.HasValue ?? false; gained = r?.Gained ?? 0;
        seconds = r?.Seconds ?? 0;
    }
    private void Log(ObsidianCanvas c, Session s)
    {
        if (selected != null && !s.Runs.Contains(selected)) { selected = null; custom = false; }
        Heading(c, showOlder ? "Archived runs" : "Run log", "Timed from the last duty start or restart. Late joins omit the time.", 196);
        if (showOlder)
        {
            if (c.Button("done", "Back to history", c.Width - 190, 8, 185, 45))
            { selected = null; showOlder = custom = false; settings.Page = 3; return; }
        }
        else if (c.Button("manual", "Add clear", c.Width - 180, 8, 176, 45, ObsidianIcon.Plus, Mint)) Edit(null);
        if (selected != null || custom)
        {
            var b = Card(c, 108, 483, custom ? "Manual clear" : "Review clear", ObsidianIcon.BagCheck);
            Field(b, 74, s.Reward, () => ImGui.Combo("##result", ref result, Results, Results.Length));
            if (result == (int)Outcome.Other) Field(b, 121, "Winner alias", () => ImGui.InputText("##other", ref winner, 33));
            else b.Text("Only confirm personal wins you actually received.", 18, 141, 18, b.Width - 36, Silver);
            Field(b, 168, "Other rare drops", () => ImGui.InputText("##notes", ref loot, 65));
            Field(b, 215, "Seconds (0 unknown)", () => ImGui.InputInt("##sec", ref seconds, 0, 0));
            Field(b, 262, "Tokens known", () => ImGui.Checkbox("##known", ref hasGain));
            if (hasGain) Field(b, 309, "Tokens gained", () => ImGui.InputInt("##gain", ref gained, 1, 5));
            b.Text(!string.IsNullOrEmpty(selected?.ObservedDrop) ? $"Observed item · {selected.ObservedDrop}" :
                "Gains are separate from your current stock.", 18, 382, 19, b.Width - 36, Silver);
            if (b.Button("save", "Save clear", 18, 415, 172, 45, ObsidianIcon.BagCheck, Mint))
            {
                if (seconds is < 0 or > 86400 || (hasGain && gained is < 0 or > 9999))
                    Tell("Check the time and tokens. Both must be nonnegative.");
                else
                {
                    var r = selected ?? new Run { At = Clock(), Manual = true };
                    r.Result = (Outcome)result; r.Winner = r.Result == Outcome.Other ? Clean(winner, 32) : "";
                    r.Loot = Clean(loot); r.Seconds = seconds;
                    r.TokenItemId = hasGain ? selected?.Gained != null ? r.TokenItemId : s.Exchange.ItemId : 0;
                    r.Gained = hasGain ? gained : null;
                    r.ReviewedByHand = true;
                    if (custom) s.Runs.Add(r);
                    custom = false; selected = null; offset = 0; Changed("Run saved.");
                }
            }
            if (b.Button("cancel", "Cancel", 202, 415, 123, 45)) { custom = false; selected = null; }
            if (selected is { Manual: true } manual && b.Button("remove", "Remove", b.Width - 148, 415, 135, 45, color: Danger))
            { s.Runs.Remove(manual); selected = null; Changed("Manual clear removed."); }
            End(c, 612); return;
        }
        float y = 116;
        if (s.Runs.Count == 0) c.Text("Waiting for the first clear.", 4, y + 19, 23, c.Width - 10, Silver);
        int i = s.Runs.Count - offset;
        foreach (var r in s.Runs.AsEnumerable().Reverse().Skip(offset).Take(7))
        {
            var text = $"#{i}   ·   {Time(r.Seconds)}   ·   {Results[(int)r.Result]} {r.Winner}";
            c.Text(text, 6, y + 14, 21, c.Width - 164, r.Result == Outcome.Mine ? Mint : Ink, true);
            var evidence = r.ReviewedByHand ? "Reviewed" : "Duty";
            var tokens = r.TokenItemId > 0 ? $"tokens (#{r.TokenItemId})" : "tokens";
            c.Text($"{r.At.LocalDateTime:g}  ·  {(r.Manual ? "Manual" : evidence)}  ·  {r.Gained?.ToString() ?? "?"} {tokens}  {r.Loot}", 6, y + 45, 18, c.Width - 164, Silver);
            if (c.Button($"review{i}", "Review", c.Width - 140, y + 6, 134, 43)) Edit(r);
            c.Line(6, y + 68, c.Width - 5, y + 68); y += 80; i--;
        }
        Pager(c, y, ref offset, s.Runs.Count, 7);
        End(c, y + 65);
    }
    private void ExchangePage(ObsidianCanvas c, Session s)
    {
        var e = s.Exchange;
        Heading(c, "Token exchange", "Set the cost and yield for this reward. No assumptions about random drops.");
        Metric(c, 108, 0, "In stock", e.Stock?.ToString() ?? "Unknown");
        Metric(c, 108, 1, "Still needed", e.Left?.ToString() ?? "Unknown", Ink);
        Metric(c, 108, 2, "Est. clears", e.More?.ToString() ?? "—", Gold);
        var b = Card(c, 230, 404, s.Reward, ObsidianIcon.Bag);
        Field(b, 76, "Token item ID", () => ImGui.InputInt("##id", ref row, 0, 0));
        Field(b, 124, "Exchange cost", () => ImGui.InputInt("##price", ref cost, 0, 0));
        Field(b, 172, "Tokens per clear", () => ImGui.InputInt("##per", ref yield, 0, 0));
        Field(b, 220, "Current stock", () => ImGui.InputInt("##stock", ref held, 0, 0));
        if (b.Button("manual", "Use manual stock", 17, 279, Math.Min(238, b.Width * .45f), 45, color: Mint)) SetStock(e, false);
        if (b.Button("scan", "Read four bags", b.Width / 2 + 5, 279, Math.Min(228, b.Width * .45f), 45)) SetStock(e, true);
        b.Text("Enter 0 for an unknown cost or yield. Bag counts require a valid item ID.", 18, 359, 18, b.Width - 36, Silver);
        Line(c, 675, "Gained for this token", $"{s.Gained} recorded");
        c.Text(e.Checked != null ? $"{(e.FromBags ? "Bags" : "Manual")}   ·   {e.Item}   ·   {e.Checked.Value.LocalDateTime:g}" : "No stock recorded yet.", 5, 726, 20, c.Width - 10, Silver);
        End(c, 762);
    }
    private void SetStock(Exchange e, bool bags)
    {
        if (cost < 0 || yield < 0 || row < 0 || (bags ? row == 0 : held < 0))
        { Tell("Check the cost, yield, current stock and item ID."); return; }
        string name = "Manual entry";
        int count = held;
        try
        {
            if (row > 0)
            {
                name = data?.GetExcelSheet<Item>().GetRowOrDefault((uint)row)?.Name.ExtractText() ?? "";
                if (name.Length == 0) { Tell("Unknown item. Check its ID."); return; }
            }
            if (bags)
            {
                var read = ReadBags();
                if (read == null) { Tell("Bags incomplete. Previous stock kept."); return; }
                count = read.GetValueOrDefault((uint)row);
            }
        }
        catch { Tell("Could not read the item. Previous stock kept."); return; }
        e.ItemId = row; e.Item = name; e.Stock = held = count; e.FromBags = bags; e.Checked = Clock(); e.Cost = cost; e.Yield = yield;
        diagnostics?.Emit(SignalKind.StateChanged);
        Changed("Exchange and stock updated.");
    }
    private void History(ObsidianCanvas c, Journal j)
    {
        Heading(c, "Farm history", "Select a past session to review its drops, recipients and clear times.");
        var totals = lifetime ??= Lifetime.Read(j);
        Metric(c, 108, 0, "Sessions", totals.Sessions.ToString());
        Metric(c, 108, 1, "Clears", totals.Clears.ToString(), Ink);
        Metric(c, 108, 2, "Personal wins", totals.Won.ToString(), Gold);
        float y = 245; int i = 0;
        foreach (var s in j.Archive.AsEnumerable().Reverse().Skip(history).Take(5))
        {
            c.Text(s.Title.Length > 0 ? s.Title : s.Reward, 4, y + 12, 23, c.Width - 158, Ink, true);
            c.Text($"{s.Started.LocalDateTime:d}  ·  {s.Runs.Count} clears  ·  {s.Seen} seen  ·  {s.Won} won", 4, y + 47, 19, c.Width - 158, Silver);
            if (c.Button($"review{i++}", "Runs", c.Width - 148, y + 9, 142, 44)) { past = s; showOlder = true; selected = null; custom = false; offset = 0; settings.Page = 1; }
            if(c.Button($"stats{i}","Efficiency",4,y+74,185,42)) {performance=s;computed=null;}
            y += 132;
        }
        Pager(c, y, ref history, j.Archive.Count, 5); if (j.Archive.Count > 5) y += 60;
        c.Text("Totals by duty", 5, y + 20, 26, c.Width - 10, Ink, true); y += 73;
        foreach (var group in totals.Duties)
        {
            c.Text(group.Title, 5, y, 22, c.Width - 10, Ink, true);
            y += 43;
            Line(c, y, $"{group.Clears} clears · {group.Wipes} wipes",
                $"{group.Seen} seen · {group.Won} won");
            y += 41;
            if (group.Timing is { } timed)
            {
                c.Text($"Best {Time(timed.Fastest)}   ·   Avg {Time(timed.Mean)}   ·   Slowest {Time(timed.Slowest)}",
                    20, y, 19, c.Width - 40, Silver);
                y += 41;
            }
            y += 10;
        }
        End(c, y + 14);
    }
}
