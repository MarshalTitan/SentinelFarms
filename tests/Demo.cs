namespace SentinelFarms;

internal static class Demo
{
    public static Feature Create(Settings settings)
    {
        var time = new DateTimeOffset(2026, 12, 18, 20, 0, 0, TimeSpan.Zero);
        var f = new Feature(settings, () => { }) { Clock = () => time };
        f.SelectCharacter(1);
        var j = f.Book!;
        var s = j.Active = new Session
        {
            Duty = 42,
            Title = "The Minstrel’s Ballad: Necron’s Embrace",
            Reward = "Mount",
            Started = time.AddHours(-2),
            Wipes = 2,
            Exchange = new Exchange { Checked = time, Item = "Trial tokens", Stock = 42, Cost = 99, Yield = 2 }
        };
        for (int i = 0; i < 16; i++)
            s.Runs.Add(new Run { At = time.AddMinutes(-100 + i * 6), Seconds = 243 + i * 4, Result = i == 3 || i == 8 ? Outcome.Other : Outcome.NoDrop, Gained = 2 });
        j.Archive.Add(new Session
        {
            Title = "Previous farm",
            Reward = "Mount",
            Started = time.AddDays(-1),
            Closed = time.AddDays(-1).AddHours(1),
            Runs = [new Run { At = time.AddDays(-1), Seconds = 243, Result = Outcome.Mine }]
        });
        f.SelectCharacter(0); f.SelectCharacter(1);
        f.SetCompanions(CompanionCard.Scan(
            () => [("SentinelGoals", true), ("SentinelDuo", true), ("SentinelInventory", false)],
            id => id == "SentinelGoals" ? "One duty  16/25" : "Duo summary is private"));
        return f;
    }
}
