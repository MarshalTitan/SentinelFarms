using SentinelFarms;
using Dalamud.Game.Text;
using Newtonsoft.Json;

void Check(bool ok, string label)
{
    if (!ok) throw new InvalidOperationException(label);
    Console.WriteLine("PASS " + label);
}
{
    var prefsToTest=new Settings{Theme=4,Opacity=.75f};
    prefsToTest.Design.TextScale=1.12f;
    prefsToTest.Design.ReducedMotion=true;
    var portable=DisplayBackup.Capture(prefsToTest);
    prefsToTest.Theme=1; prefsToTest.Design.TextScale=1;
    Check(DisplayBackup.Restore(prefsToTest,portable,false) && prefsToTest.Theme==1 &&
        DisplayBackup.Restore(prefsToTest,portable,true) && prefsToTest.Theme==4 &&
        prefsToTest.Design.TextScale==1.12f && prefsToTest.Design.ReducedMotion,"Safe preview and display restore");
    Check(!DisplayBackup.Restore(prefsToTest,portable.Replace("0.75","2.6"),true) &&
        !DisplayBackup.Restore(prefsToTest,portable.Replace("Opacity","Webhook"),true) &&
        !DisplayBackup.Restore(prefsToTest,"{}",true) && !portable.Contains("Profiles") &&
        !portable.Contains("Characters") && prefsToTest.Opacity==.75f,"No personal data, partial or unsafe input");
}
var t = new DateTimeOffset(2026, 12, 18, 20, 0, 0, TimeSpan.Zero);
var measured = new Session {Duty=100,Started=t.AddHours(-2),Wipes=2,Exchange=new(){Cost=99,Stock=95,Yield=2}, Runs=[new(){At=t.AddMinutes(-30), Seconds=172, Result=Outcome.Mine},new(){At=t, Result=Outcome.Unreviewed}]};
var previous=new Session {Duty=100,Started=t.AddHours(-5),Closed=t.AddHours(-4),Runs=[new(){Seconds=140}]};
var study=Efficiency.Measure(new Journal {Archive=[previous]},measured,t);
Check(study is {Hours:2,RunsPerHour:1,IntervalMinutes:30,HoursLeft:2,MeanSession:1,SessionsLeft:2},"Wall-clock forecast includes downtime");
Check(study is {DropRate:100,Sample:3,PriorBest:140,Best:172,Unknown:1},"Unreviewed drops excluded");
{
    var sampleHistory=new Journal {Archive=[previous]};
    Check(study.HistoricalPace==1 && study.PriorDropRate==null,"Prior wall-clock pace, unknown item");
    previous.RewardItemId=42;measured.RewardItemId=42;previous.Runs[0].Result=Outcome.NoDrop;
    Check(Efficiency.Measure(sampleHistory,measured,t) is {PriorReviews:1,PriorDropRate:0},"Known prior loss counts on same target");
    measured.RewardItemId=73;
    Check(Efficiency.Measure(sampleHistory,measured,t).PriorDropRate==null,"Different reward targets stay separate");
    Check(new Session {GoalCount=2,PartyDone=[2,3]}.RemainingMembers==1,"Inactive slots excluded from party completion");
}
Check(Efficiency.Measure(new(),new(),t) is {DropRate:null,HoursLeft:null,SessionsLeft:null},"No evidence stays unknown");
var options = new Settings();
Check(options.Theme == SentinelCore.UI.Obsidian.Theme, "Obsidian default");
Check(options.Open(11) != options.Open(22) && options.Open(11) == options.Open(11), "Character isolation");
var settings = new Settings();
using var fixture = Demo.Create(settings);
var book = fixture.Book!;
var data = JsonConvert.SerializeObject(settings);
var again = JsonConvert.DeserializeObject<Settings>(data)!;
Check(JsonConvert.SerializeObject(again.Open(1)) == JsonConvert.SerializeObject(book), "Per-character JSON roundtrip");
fixture.SelectCharacter(0);
Check(fixture.Book == null && fixture.Summary() == "Waiting for character", "Logout clears live state");
fixture.SelectCharacter(1);
Check(fixture.Book == book, "Login restores data");

var s = book.Active!;
Check(s.Seen == 2 && s.Won == 0 && s.Streak == 7 && s.Reviewed == 16, "Drops distinct from personal wins");
Check(s.Exchange.Left == 57 && s.Exchange.More == 29 && s.Gained == 32, "Round up exchange estimate and separate earned tokens");
var summary = fixture.Summary();
Check(summary.Contains("Clears 16") && summary.Contains("Drops 2") && summary.Contains("Mounts won 0") &&
    summary.Contains("42/99 tokens") && summary.Split('\n').Length == 2 && summary.Length <= 160, "Hub tracks targeted mounts and exchange stock");
var privateSession = new Journal { Active = new Session { Reward = "PRIVATE", Runs = [new Run { Result = Outcome.Mine, Winner = "PRIVATE" }] } };
Check(!fixture.Describe(privateSession).Contains("PRIVATE") && fixture.Describe(privateSession).Contains("Token stock unknown")
    && fixture.Describe(privateSession).Contains("Rewards won 1"), "Unknown stock and custom reward stay distinct from mounts");
s.Exchange.Yield = 0;
Check(s.Exchange.More == null, "No inferred yield");
s.Exchange.Stock = 125; s.Exchange.Yield = 2;
Check(s.Exchange.Left == 0 && s.Exchange.More == 0, "Exchange limit");
var a = new Attempt();
var farm = new Session();
a.Start(farm, 42, "Example", 100);
Check(!a.Finish(farm, 99, 1100, t) && a.Running, "Ignore unrelated completions");
Check(a.Wipe(farm, 42) && !a.Wipe(farm, 42) && farm.Wipes == 1, "Wipe counted once");
Check(!a.Finish(farm, 42, 1200, t) && farm.Runs.Count == 0, "No clear on wipe");
a.Start(farm, 42, "Example", 2000);
a.Start(farm, 42, "Example", 6000);
Check(a.Finish(farm, 42, 9500, t) && !a.Finish(farm, 42, 9600, t) && farm.Runs.Single().Seconds == 7, "Duplicate start and completion");
a.Start(farm, 42, "Example", null);
Check(a.Finish(farm, 42, 14500, t) && farm.Times.Length == 1, "Late join without fictitious duration");
a.Start(farm, 99, "Other", 16000);
Check(!a.Running && !a.Finish(farm, 99, 16600, t), "Lock one duty per session");
s.Runs.Add(new Run { At = t });
Check(s.Streak == 0 && s.Reviewed == 16, "Unknown loot breaks dry streak");
book.Close(t); book.Close(t);
Check(book.Active == null && book.Archive.Count == 2, "Close and preserve session");

var late = new Session { Reward = "Mount" };
a.Reset();
Check(!a.Join(late, 0, "Unknown") && a.Join(late, 17, "Late duty"), "Late join attaches when a real duty is known");
Check(a.Wipe(late, 17) && !a.Join(late, 17, "Late duty"), "A started duty flag cannot undo a wipe");
a.Start(late, 17, "Late duty", 10000);
Check(a.Finish(late, 17, 14500, t) && !a.Join(late, 17, "Late duty"), "A stale started flag cannot duplicate a clear");
a.Reset();
Check(!a.Join(late, 71, "Other") && a.Join(late, 17, "Late duty") && a.Finish(late, 17, 15500, t) &&
    late.Runs[^1].Seconds == 0, "New zone permits the next late join for the bound duty");

var run = late.Runs[^1];
RewardItem Item(uint id) => id switch
{
    9 => new(9, "Whistle", true), 10 => new(10, "Another mount", true),
    55 => new(55, "Token", false), _ => default
};
Check(Rewards.IsLoot(XivChatType.LootNotice, true) && Rewards.IsLoot(XivChatType.LootRoll, true) &&
    !Rewards.IsLoot(XivChatType.Party, true) && !Rewards.IsLoot(XivChatType.LootNotice, false), "Senderless loot channels only");
Check(!Rewards.Record(late, run, Item(55), false) && !Rewards.Record(late, run, default, true), "Nonmounts and missing rows never count");
Check(Rewards.Record(late, run, Item(9), false) && !Rewards.Record(late, run, Item(9), false) &&
    run.Result == Outcome.Seen && run.ObservedDrop == "Whistle" && late.Won == 0, "A duplicate loot link is one sighting and no win");
var before = new Dictionary<uint, int> { [9] = 1, [55] = 7 };
late.Exchange = new Exchange { ItemId = 55, FromBags = true, Stock = 7, Yield = 2, Cost = 12 };
Check(!Rewards.Compare(late, run, before, before, t, Item) && !Rewards.Compare(late, run, before, null, t, Item) &&
    run.Gained == null && late.Won == 0, "Existing holdings and missing bags never infer a win or zero yield");
var after = new Dictionary<uint, int> { [9] = 2, [55] = 8 };
Check(Rewards.Compare(late, run, before, after, t, Item) && run.Result == Outcome.Mine &&
    late.Seen == 1 && late.Won == 1 && run.Gained == 1, "Positive reward and token deltas promote a sighting to a win");
after[55]++;
Check(Rewards.Compare(late, run, before, after, t, Item) && !Rewards.Compare(late, run, before, after, t, Item) &&
    late.Gained == 2 && late.Exchange.Stock == 9 && late.Exchange.More == 2, "Split receipts use cumulative net gain exactly once");
Check(!Rewards.Record(late, run, Item(9), false) && run.Result == Outcome.Mine, "Later notices cannot downgrade a confirmed gain");
late.Exchange.ItemId = 88;
Check(late.Gained == 0, "Changing exchange token never mixes earned quantities");
late.Exchange.ItemId = 55;
run.Result = Outcome.Other;
run.Winner = "Guest";
run.Gained = 5;
run.ReviewedByHand = true;
after[55] = 22;
Rewards.Compare(late, run, before, after, t, Item);
Check(run.Result == Outcome.Other && run.Winner == "Guest" && run.Gained == 5 &&
    late.WithoutWin == 1 && late.Streak == 0 && late.Exchange.Stock == 22, "Review locks the winner and gain independently of current stock");
late.Exchange.FromBags = false;
var unobserved = new Run();
Check(!Rewards.Compare(late, unobserved, null, before, t, Item) && unobserved.Result == Outcome.Unreviewed &&
    late.Exchange.Stock == 22, "Missing baseline preserves manual stock and unconfirmed results");
late.RewardItemId = 9;
Check(!Item(10).Matches(late) && Item(9).Matches(late), "One exact item selection overrides the mount category");
late.RewardItemId = 0; late.Reward = "TOKEN";
Check(Item(55).Matches(late) && !Item(9).Matches(late), "Custom names require an exact localized match");
Check(!Rewards.Record(late, new Run { Manual = true }, Item(55), true), "Manual clear is never rewritten");
Check(JsonConvert.DeserializeObject<Session>(JsonConvert.SerializeObject(late))!.Runs[^1].ReviewedByHand,
    "Manual lock survives a reload");
Check(Companion.Read(() => "2 shared goals\nNext priority").Second == "Next priority" &&
    Companion.Read(() => "Duo summary is private").First == "Duo summary is private", "Only approved summaries are displayed");
Check(Companion.Read(() => throw new Exception()).First == "Unavailable" &&
    Companion.Read(() => null).First == "Unavailable" && Companion.Read(() => new string('x', 257)).First == "Unavailable" &&
    Companion.Read(() => "alpha\nbeta\ngamma").First == "Unavailable", "Unloaded or malformed optional providers degrade locally");
Check(!fixture.Command("companions") && settings.Page == 4, "Companion command opens that panel");
var queried = new List<string>();
var companions = CompanionCard.Scan(
    () => [("sentinelgoals", true), ("SentinelGoals", false), ("SentinelDuo", false), ("unrelated", true)],
    id => { queried.Add(id); return "2 active goals"; });
Check(queried.SequenceEqual(["SentinelGoals"]) && companions.Length == 3 &&
    companions[0].Loaded && companions[0].Description(42).Contains("One duty goal ID 42"),
    "Query only loaded approved providers and keep the duty hint");
Check(companions[1] is { Status: "INSTALLED · INACTIVE", Loaded: false, Summary: null } &&
    companions[2] is { Status: "MISSING", Loaded: false, Summary: null },
    "Inactive and missing companions are distinct and optional");
companions = CompanionCard.Scan(() => [("SentinelDuo", true), ("SentinelInventory", true)],
    id => id == "SentinelDuo" ? "Duo summary is private" : throw new InvalidOperationException());
Check(!companions[0].Loaded && companions[1].Loaded && companions[1].Description(0).Contains("private")
    && companions[2].Loaded && companions[2].Description(0).Contains("summary unavailable"),
    "Separate load state from privacy choices and summary failures across refreshes");
companions = CompanionCard.Scan(() => throw new InvalidOperationException(), _ => "ignored");
Check(companions.All(card => card.State == CompanionState.Unknown && card.Summary == null),
    "Failed plugin enumeration never reports missing or stale summaries");
var totals = Lifetime.Read(new Journal { Active = late, Archive = [new Session
    { Duty = late.Duty, Runs = [new Run { Seconds = 10, Result = Outcome.Mine }], Wipes = 2 }] });
Check(totals.Sessions == 2 && totals.Duties.Single() is { Clears: 3, Won: 1, Seen: 2, Wipes: 3,
    Timing: { Fastest: 4, Slowest: 10, Mean: 7 } }, "Lifetime statistics combine active and archived runs, excluding unknown times");

if (!args.Contains("--logic-only")) SurfaceTests.Run();
