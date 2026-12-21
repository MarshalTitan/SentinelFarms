using Dalamud.Game.Chat;
using Dalamud.Game.Inventory;
using Dalamud.Game.Inventory.InventoryEventArgTypes;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace SentinelFarms;

// Evidence is scoped to one attempt. No player names, raw chats or bag snapshots leave memory.
internal readonly record struct RewardItem(uint Id, string Name, bool Mount)
{
    public bool Matches(Session s) => Id != 0 && !string.IsNullOrWhiteSpace(Name) &&
        (s.RewardItemId > 0 ? Id == s.RewardItemId :
            s.Reward.Equals("Mount", StringComparison.OrdinalIgnoreCase) ? Mount :
            s.Reward.Equals(Name, StringComparison.OrdinalIgnoreCase));
}

internal static class Rewards
{
    public static bool IsLoot(XivChatType type, bool noSender) =>
        noSender && type is XivChatType.LootNotice or XivChatType.LootRoll;

    public static bool Record(Session s, Run run, RewardItem item, bool received)
    {
        if (run.Manual || run.ReviewedByHand || !item.Matches(s) ||
            run.Result == Outcome.Mine || (!received && run.Result != Outcome.Unreviewed)) return false;
        run.Result = received ? Outcome.Mine : Outcome.Seen;
        run.ObservedDrop = item.Name;
        return true;
    }

    public static bool Compare(Session s, Run run, IReadOnlyDictionary<uint, int>? before,
        IReadOnlyDictionary<uint, int>? after, DateTimeOffset at, Func<uint, RewardItem> lookup)
    {
        if (after == null || run.Manual) return false;
        var changed = false;
        var e = s.Exchange;
        if (e is { FromBags: true, ItemId: > 0 })
        {
            var key = (uint)e.ItemId;
            var stock = after.GetValueOrDefault(key);
            if (e.Stock != stock)
            {
                e.Stock = stock;
                e.Checked = at;
                changed = true;
            }
            if (before != null && !run.ReviewedByHand)
            {
                // Repeated snapshots describe one net gain. Never sum overlapping notifications.
                var gain = stock - before.GetValueOrDefault(key);
                if (gain is > 0 and <= 9999 && (run.Gained == null ||
                        (run.TokenItemId == e.ItemId && gain > run.Gained)))
                {
                    run.Gained = gain;
                    run.TokenItemId = e.ItemId;
                    changed = true;
                }
            }
        }
        if (before == null || run.ReviewedByHand || run.Result == Outcome.Mine) return changed;
        foreach (var (key, count) in after)
        {
            if (count <= before.GetValueOrDefault(key) || s.RewardItemId > 0 && s.RewardItemId != key) continue;
            if (Record(s, run, lookup(key), true)) return true;
        }
        return changed;
    }
}

internal sealed partial class Feature
{
    private readonly IChatGui? chat;
    private readonly Queue<(long At, uint Id)> lootLinks = new();
    private volatile bool listening, bagsChanged, linksChanged;
    private Run? cleared;
    private long completedAt;
    private uint territory;
    private Dictionary<uint, int>? startingBags;
    private static readonly GameInventoryType[] Bags =
        [GameInventoryType.Inventory1, GameInventoryType.Inventory2, GameInventoryType.Inventory3, GameInventoryType.Inventory4];

    private RewardItem Lookup(uint id)
    {
        try
        {
            if (id is > 0 and < 500000 && data?.GetExcelSheet<Item>().GetRowOrDefault(id) is { } item)
            {
                var mount = item.ItemAction.RowId != 0 && item.ItemAction.ValueNullable is { } action
                    && action.Action.RowId == 1322 && action.Data[0] != 0;
                return new(id, Clean(item.Name.ExtractText()), mount);
            }
        }
        catch { /* No live row. Leave the award for review. */ }
        return default;
    }

    private Dictionary<uint, int>? ReadBags()
    {
        if (inventory == null || !Live) return null;
        try
        {
            var result = new Dictionary<uint, int>(140);
            foreach (var type in Bags)
            {
                var items = inventory.GetInventoryItems(type);
                if (items.Length != 35) return null;
                foreach (var item in items)
                {
                    if (item.IsEmpty) continue;
                    if (item.BaseItemId == 0 || item.Quantity <= 0) return null;
                    result[item.BaseItemId] = checked(result.GetValueOrDefault(item.BaseItemId) + item.Quantity);
                }
            }
            return result;
        }
        catch { return null; }
    }

    private void OpenEvidence()
    {
        StopEvidence();
        if (client == null || !Live || client.IsPvP || client.TerritoryType == 0) return;
        territory = client.TerritoryType;
        startingBags = ReadBags();
        listening = true;
    }

    private void StopEvidence()
    {
        listening = false;
        lock (lootLinks) lootLinks.Clear();
        bagsChanged = linksChanged = false;
        cleared = null;
        startingBags = null;
    }

    private void InventoryChanged(IReadOnlyCollection<InventoryEventArgs> _)
    {
        if (listening) bagsChanged = true;
    }

    private void LootNotice(IHandleableChatMessage message)
    {
        if (!listening || !Rewards.IsLoot(message.LogKind, message.OriginalSender.IsEmpty)) return;
        try
        {
            // Only game item links from senderless loot channels. No chat text or party identities.
            var links = SeString.Parse(message.OriginalMessage.Data.Span).Payloads;
            lock (lootLinks)
            {
                if (!listening) return;
                foreach (var part in links)
                {
                    if (part is not ItemPayload item || item.ItemId == 0) continue;
                    if (lootLinks.Count >= 64) lootLinks.Dequeue();
                    lootLinks.Enqueue((Environment.TickCount64, item.ItemId));
                    linksChanged = true;
                }
            }
        }
        catch { /* Missing or malformed links are unconfirmed. */ }
    }

    private void Evidence(Session s)
    {
        if (!listening || cleared is not { } run) return;
        if (!Live || client?.TerritoryType != territory || client.IsPvP ||
            Environment.TickCount64 - completedAt > 300_000) { StopEvidence(); return; }
        var changed = false;
        linksChanged = false;
        while (true)
        {
            (long At, uint Id) link;
            lock (lootLinks) if (!lootLinks.TryDequeue(out link)) break;
            // Some loot events arrive just before the duty completion event.
            if (link.At >= completedAt - 5000 && link.At <= completedAt + 300_000)
                changed |= Rewards.Record(s, run, Lookup(link.Id), false);
        }
        if (bagsChanged)
        {
            bagsChanged = false;
            var old = s.Exchange.Stock;
            changed |= Rewards.Compare(s, run, startingBags, ReadBags(), Clock(), Lookup);
            if (old != s.Exchange.Stock && held == old && row == s.Exchange.ItemId)
                held = s.Exchange.Stock ?? 0;
        }
        if (changed)
        {
            diagnostics?.Emit(SentinelCore.Diagnostics.SignalKind.Milestone);
            Changed();
        }
    }
}
