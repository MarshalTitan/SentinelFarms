using Newtonsoft.Json;

namespace SentinelFarms;

public enum Outcome { Unreviewed, NoDrop, Seen, Other, Mine }
public sealed class Run
{
    public DateTimeOffset At { get; set; }
    public int Seconds { get; set; }
    public bool Manual { get; set; }
    public Outcome Result { get; set; }
    public string Winner { get; set; } = "";
    public string Loot { get; set; } = "";
    public int? Gained { get; set; }
    public int TokenItemId { get; set; }
    public bool ReviewedByHand { get; set; }
    public string ObservedDrop { get; set; } = "";
}

public sealed class Exchange
{
    public int ItemId { get; set; }
    public string Item { get; set; } = "";
    public int? Stock { get; set; }
    public DateTimeOffset? Checked { get; set; }
    public bool FromBags { get; set; }
    public int Cost { get; set; }
    public int Yield { get; set; }
    [JsonIgnore] public int? Left => Stock is int held && Cost > 0 ? Math.Max(Cost - held, 0) : null;
    [JsonIgnore] public int? More => Left is int n && Yield > 0 ? (int)Math.Ceiling(n / (double)Yield) : null;
}

public sealed class Session
{
    public uint Duty { get; set; }
    public string Title { get; set; } = "";
    public string Reward { get; set; } = "";
    public int RewardItemId { get; set; }
    public DateTimeOffset Started { get; set; }
    public DateTimeOffset? Closed { get; set; }
    public int GoalCount { get; set; }
    public HashSet<int> PartyDone { get; set; }=[];
    public int Wipes { get; set; }
    public List<Run> Runs { get; set; } = [];
    public Exchange Exchange { get; set; } = new();
    [JsonIgnore] public int RemainingMembers => Math.Clamp(GoalCount,0,8) -
        PartyDone.Count(i=>i>=1 && i<=Math.Clamp(GoalCount,0,8));
    [JsonIgnore] public int Seen => Runs.Count(r => r.Result is Outcome.Seen or Outcome.Other or Outcome.Mine);
    [JsonIgnore] public int Won => Runs.Count(r => r.Result == Outcome.Mine);
    [JsonIgnore] public int Reviewed => Runs.Count(r => r.Result != Outcome.Unreviewed);
    [JsonIgnore] public int[] Times => Runs.Where(r => r.Seconds > 0).Select(r => r.Seconds).ToArray();
    [JsonIgnore] public int Streak => Runs.AsEnumerable().Reverse().TakeWhile(r => r.Result == Outcome.NoDrop).Count();
    [JsonIgnore] public long Gained => Runs.Where(r => r.TokenItemId == Exchange.ItemId).Sum(r => (long)(r.Gained ?? 0));
    [JsonIgnore] public int WithoutWin => Runs.AsEnumerable().Reverse().TakeWhile(r => r.Result is Outcome.NoDrop or Outcome.Other).Count();
    public bool Bind(uint duty, string title)
    {
        if (duty == 0 || (Duty != 0 && Duty != duty)) return false;
        Duty = duty;
        if (Title.Length == 0) Title = string.IsNullOrWhiteSpace(title) ? $"Duty #{duty}" : title;
        return true;
    }
}

// A clear can close only a matching, open attempt. A wipe suspends it until the next pull.
internal sealed class Attempt
{
    private uint id;
    private long? start;
    private bool open;
    internal bool Running => open;
    internal bool CanAttach { get; private set; } = true;
    internal void Reset() { open = false; id = 0; start = null; CanAttach = true; }
    private void Suspend() { Reset(); CanAttach = false; }
    internal void Start(Session s, uint duty, string title, long? now)
    {
        if (!s.Bind(duty, title)) { Suspend(); return; }
        if (open && id == duty && start.HasValue) return;
        open = true; id = duty; start = now; CanAttach = false;
    }
    internal bool Join(Session s, uint duty, string title)
    {
        if (!CanAttach || duty == 0 || (s.Duty != 0 && s.Duty != duty)) return false;
        Start(s, duty, title, null);
        return open;
    }
    internal bool Wipe(Session s, uint duty)
    {
        if (!open || duty != id || s.Duty != duty) return false;
        s.Wipes++; Suspend(); return true;
    }
    internal bool Finish(Session s, uint duty, long now, DateTimeOffset at)
    {
        if (!open || duty != id || s.Duty != duty) return false;
        long ms = start.HasValue ? now - start.Value : 0;
        s.Runs.Add(new Run { At = at, Seconds = ms is > 0 and <= 86400000 ? Math.Max(1, (int)(ms / 1000)) : 0 });
        Suspend();
        return true;
    }
}
public sealed class Journal
{
    public bool ShareWithDuo { get; set; }
    public Session? Active { get; set; }
    public List<Session> Archive { get; set; } = [];
    public IEnumerable<Session> All() => Active == null ? Archive : Archive.Append(Active);
    public void Close(DateTimeOffset at)
    {
        if (Active == null) return;
        if (Active.Runs.Count > 0 || Active.Wipes > 0) { Active.Closed = at; Archive.Add(Active); }
        Active = null;
    }
}

// Rebuild lifetime totals on a journal change, never by scanning archived runs each frame.
internal sealed record Pace(int Fastest, double Mean, int Slowest)
{
    internal static Pace? Read(IEnumerable<int> times)
    {
        var values = times.ToArray();
        return values.Length == 0 ? null : new(values.Min(), values.Average(), values.Max());
    }
}
internal sealed record DutyTotals(string Title, int Clears, int Wipes, int Seen, int Won, Pace? Timing);
internal sealed record Lifetime(int Sessions, int Clears, int Won, DutyTotals[] Duties)
{
    internal static Lifetime Read(Journal journal)
    {
        var all = journal.All().ToArray();
        var duties = all.Where(s => s.Duty != 0).GroupBy(s => s.Duty).Select(group =>
            new DutyTotals(group.First().Title, group.Sum(s => s.Runs.Count), group.Sum(s => s.Wipes),
                group.Sum(s => s.Seen), group.Sum(s => s.Won), Pace.Read(group.SelectMany(s => s.Times)))).ToArray();
        return new(all.Length, all.Sum(s => s.Runs.Count), all.Sum(s => s.Won), duties);
    }
}
