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

internal sealed partial class Feature
{
    private IDalamudPluginInterface? ipc;
    private Companion[]? cards;
    private long readAt;
    private static readonly (string Plugin, ObsidianIcon Icon)[] Providers =
        [("Goals", ObsidianIcon.Target), ("Duo", ObsidianIcon.Layers), ("Inventory", ObsidianIcon.Bag)];

    private void Companions(ObsidianCanvas c, Session? session)
    {
        Heading(c, "Companions", "Local summaries refresh while this page is open.", 153);
        var now = Environment.TickCount64;
        if (c.Button("refresh", "Refresh", c.Width - 148, 9, 146, 44) || cards == null || now >= readAt)
        {
            readAt = now + 3000;
            cards = Providers.Select(p => Companion.Read(() =>
            {
                var gate = ipc?.GetIpcSubscriber<string>($"Sentinel.Sentinel{p.Plugin}.Summary.v1");
                return gate?.HasFunction == true ? gate.InvokeFunc() : null;
            })).ToArray();
        }
        for (int index = 0; index < Providers.Length; index++)
        {
            var (plugin, icon) = Providers[index];
            var box = Card(c, 108 + index * 201, 185, "Sentinel " + plugin, icon);
            var value = cards[index];
            box.Text(value.First, 20, 93, 21, box.Width - 40, Ink, true);
            var hint = index switch
            {
                0 when session?.Duty > 0 => $"One duty goal ID {session.Duty}",
                0 => "Pin a goal in /sgoals",
                1 => "Manage local summary sharing in /sduo share",
                _ => "Check watches in /sinventory supplies"
            };
            box.Text(value.Second.Length == 0 ? hint : value.Second, 20, 143, 19, box.Width - 40, Silver);
        }
        if (session?.Duty > 0)
            c.Text($"Use duty ID {session.Duty} in Goals to track this duty independently.", 4, 741, 19, c.Width - 8, Silver);
        End(c, 767);
    }
}
