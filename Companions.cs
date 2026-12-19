using Dalamud.Bindings.ImGui;
using Dalamud.Plugin;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelFarms;

// Provider snapshots are display-only, without any implicit writes or activity triggers.
internal readonly record struct Companion(string First, string Second)
{
    public static Companion Read(Func<string?> fetch)
    {
        try
        {
            var text = fetch();
            if (!string.IsNullOrWhiteSpace(text) && text.Length <= 256)
            {
                var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (lines.Length is 1 or 2 && lines.All(line => !line.Any(char.IsControl)))
                    return new(lines[0], lines.Length == 2 ? lines[1] : "");
            }
        }
        catch { /* A provider may be unloaded while the window is open. */ }
        return new("Unavailable", "");
    }
}

internal enum CompanionState { Unknown, Missing, Inactive, Loaded }

internal readonly record struct CompanionCard(string Id, CompanionState State, Companion? Summary)
{
    private static readonly string[] Allowed = ["SentinelGoals", "SentinelDuo", "SentinelInventory"];
    internal bool Loaded => State == CompanionState.Loaded;
    internal string Status => State switch
    {
        CompanionState.Loaded => "LOADED",
        CompanionState.Inactive => "INSTALLED · INACTIVE",
        CompanionState.Missing => "MISSING",
        _ => "UNKNOWN"
    };

    internal static CompanionCard[] Scan(Func<IEnumerable<(string Id, bool Loaded)>> installed, Func<string, string?> fetch)
    {
        var states = Enumerable.Repeat(CompanionState.Missing, Allowed.Length).ToArray();
        try
        {
            foreach (var item in installed())
            {
                int index = Array.FindIndex(Allowed, id => string.Equals(id, item.Id, StringComparison.OrdinalIgnoreCase));
                if (index < 0 || states[index] == CompanionState.Loaded) continue;
                states[index] = item.Loaded ? CompanionState.Loaded : CompanionState.Inactive;
            }
        }
        catch { Array.Fill(states, CompanionState.Unknown); }

        return Allowed.Select((id, i) => new CompanionCard(id, states[i],
            states[i] == CompanionState.Loaded ? Companion.Read(() => fetch(id)) : null)).ToArray();
    }

    internal string Description(uint duty)
    {
        string hint = Id switch
        {
            "SentinelGoals" when duty > 0 => $"One duty goal ID {duty}",
            "SentinelGoals" => "Pin a goal in /sgoals",
            "SentinelDuo" => "Manage local summary sharing in /sduo share",
            _ => "Check watches in /sinventory supplies"
        };
        if (Summary is { } value)
            return (value.First == "Unavailable" ? "Local summary unavailable" : value.First)
                + "\n" + (value.Second.Length == 0 ? hint : value.Second);
        return State switch
        {
            CompanionState.Inactive => "Enable in Dalamud to show the local summary.",
            CompanionState.Missing => "Install from the Sentinel catalog to show the local summary.",
            _ => "Plugin list unavailable. Use Refresh to try again."
        };
    }
}

internal sealed partial class Feature
{
    private IDalamudPluginInterface? ipc;
    private CompanionCard[]? cards;
    private long readAt;
    private volatile bool companionsChanged;

    private void InvalidateCompanions(IActivePluginsChangedEventArgs _) => companionsChanged = true;

    // Fresh() discards all cached summaries when the character changes.
    internal void SetCompanions(CompanionCard[] snapshot)
    {
        cards = snapshot;
        readAt = Environment.TickCount64 + 3000;
    }

    private void Companions(ObsidianCanvas c, Session? session)
    {
        Heading(c, "Companions", "Optional plugins   ·   Local summaries refresh while this page is open.", 153);
        if (c.Button("refresh", "Refresh", c.Width - 148, 9, 146, 44) || cards == null || companionsChanged
            || ipc != null && Environment.TickCount64 >= readAt)
        {
            companionsChanged = false;
            SetCompanions(CompanionCard.Scan(
                () => ipc?.InstalledPlugins.Select(p => (p.InternalName, p.IsLoaded)) ?? [],
                id =>
                {
                    var gate = ipc?.GetIpcSubscriber<string>($"Sentinel.{id}.Summary.v1");
                    return gate?.HasFunction == true ? gate.InvokeFunc() : null;
                }));
        }

        c.Cursor(0, 108);
        foreach (var card in cards!)
            SentinelStatusCard.DrawPlugin(card.Id, card.Id.Replace("Sentinel", "Sentinel "), card.Status, card.Loaded,
                required: false, scale: c.Scale, description: card.Description(session?.Duty ?? 0));
        var bottom = (ImGui.GetCursorScreenPos().Y - c.Origin.Y) / c.Scale;
        if (session?.Duty > 0)
        {
            c.Text($"Use duty ID {session.Duty} in Goals to track this duty independently.", 4, bottom + 29, 19, c.Width - 8, Silver);
            bottom += 54;
        }
        End(c, bottom);
    }
}
