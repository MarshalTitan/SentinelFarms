using System.Text.Json;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using SentinelCore.Ipc;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelFarms;

internal sealed record Efficiency(double? Hours, double? RunsPerHour, double? IntervalMinutes, double? HoursLeft,
    int? SessionsLeft, int? Best, int? PriorBest, int Unknown, double? DropRate, int Sample, double? MeanSession,
    double? HistoricalPace,double? PriorDropRate,int PriorReviews,int PriorSessions)
{
    internal static double? Elapsed(Session s, DateTimeOffset now)
    {
        if (s.Started==default) return null;
        var hours=((s.Closed??now)-s.Started).TotalHours;
        return hours>0 ? hours : null;
    }

    internal static Efficiency Measure(Journal j, Session s, DateTimeOffset now)
    {
        // Wall clock includes retries, queue time and waiting between duties. Never mix duty IDs.
        var hours=Elapsed(s,now);
        var prior=j.Archive.Where(x=>x.Duty==s.Duty && x.Duty!=0 && x.Started<s.Started &&
            x.Closed!=null && Elapsed(x,now)>0).ToList();
        var attempts=prior.Append(s).Where(x=>Elapsed(x,now)>0).ToArray();
        double total=attempts.Sum(x=>Elapsed(x,now)!.Value);
        int count=attempts.Sum(x=>x.Runs.Count);
        var times=s.Runs.Where(x=>x.At>=s.Started && x.At<=(s.Closed??now)).Select(x=>x.At).Order().ToArray();
        double? frequency=hours>0?s.Runs.Count/hours:null;
        double? gap=times.Length>=2?(times[^1]-times[0]).TotalMinutes/(times.Length-1):null;
        double? hoursLeft=s.Exchange.More switch
        {
            0=>0, int n when count>0=>total/count*n, _=>null
        };
        double? mean=prior.Count>0?prior.Average(x=>Elapsed(x,now)):null;
        int? sessions=hoursLeft==0 ? 0 : mean>0 && hoursLeft!=null ?
            (int)Math.Min(int.MaxValue,Math.Ceiling(hoursLeft.Value/mean.Value)) : null;
        var matching=prior.Where(x=>s.RewardItemId>0 && x.RewardItemId==s.RewardItemId).ToArray();
        int reviews=matching.Sum(x=>x.Reviewed);
        double? rate=reviews>0 ? matching.Sum(x=>100d*x.Seen)/reviews : null;
        double previousHours=prior.Sum(x=>Elapsed(x,now)!.Value);
        double? priorPace=previousHours>0 ? prior.Sum(x=>x.Runs.Count)/previousHours : null;
        return new(hours,frequency,gap,hoursLeft,sessions,s.Times.Cast<int?>().Min(),
            prior.SelectMany(x=>x.Times).Cast<int?>().Min(),s.Runs.Count-s.Reviewed,
            s.Reviewed>0?100d*s.Seen/s.Reviewed:null,count,mean,priorPace,rate,reviews,prior.Count);
    }
}
internal sealed record ProgressFact(uint Duty,int Clears,int? Token,int? Held,int? Goal,uint? Mount);

internal sealed partial class Feature
{
    private Session? performance;
    private PlanningPort? planPort;
    private ICallGateProvider<string>? progressProvider;
    private ProgressFact? other;
    private long refreshPartner;
    private Efficiency? computed;
    private long measured;
    private bool Available => Live && ipc!=null && framework?.IsInFrameworkUpdateThread==true && !PlanningPort.Private(ipc);
    private void Register(IDalamudPluginInterface pi)
    {
        planPort=new(pi,"SentinelFarms",Offers,
                snapshot:()=>framework?.IsInFrameworkUpdateThread==true ? DisplayBackup.Capture(settings) : "",
                restore:(json,apply)=>{
                    if(framework?.IsInFrameworkUpdateThread!=true || !DisplayBackup.Restore(settings,json,apply))return false;
                    if(apply)SaveSoon();
                    return true;
                });
        try
        {
            progressProvider=pi.GetIpcProvider<string>("Sentinel.SentinelFarms.Progress.v1");
            progressProvider.RegisterFunc(Progress);
        } catch {}
    }
    private void Unregister()
    {
        try {progressProvider?.UnregisterFunc();}catch{}
        planPort?.Dispose();
    }
    private string Progress()
    {
        if (!Available || Book is not {ShareWithDuo:true,Active:{ Duty:>0 } s}) return "";
        uint? mount=null;
        if (s.RewardItemId>0 && data?.GetExcelSheet<Lumina.Excel.Sheets.Item>()
            .GetRowOrDefault((uint)s.RewardItemId)?.ItemAction.ValueNullable is {} action && action.Action.RowId==1322 &&
            action.Data[0]>0) mount=action.Data[0];
        var e=s.Exchange;
        return JsonSerializer.Serialize(new ProgressFact(s.Duty,s.Runs.Count,e.ItemId>0?e.ItemId:null,
            e.ItemId>0?e.Stock:null,e.ItemId>0 && e.Cost>0?e.Cost:null,mount));
    }
    private IEnumerable<ActivityOffer> Offers()
    {
        if (!Available || Book?.Active is not { Duty: >0 } s || (s.Won>0 || s.Exchange.Left==0 || s.GoalCount>0) && s.RemainingMembers==0 || attempt.Running) return [];
        var metrics=Efficiency.Measure(Book,s,Clock());
        var duration=metrics.IntervalMinutes??(s.Times.Length>0?s.Times.Average()/60d:0);
        if (!(duration>0 && duration<=1440)) return [];
        var title=Name(s.Duty);
        if (string.IsNullOrWhiteSpace(title)) return [];
        bool mount=s.RewardItemId>0?Lookup((uint)s.RewardItemId).Mount:s.Reward.Equals("Mount",StringComparison.OrdinalIgnoreCase);
        return [new ActivityOffer(mount?"Mount":"Collection",Clean(title),$"{s.Runs.Count} clears recorded in open farm",
            s.Exchange.More>0 ? $"Token exchange · {s.Exchange.More} estimated clears remaining" : "One more reward attempt",
            (int)Math.Ceiling(duration),10,58,RowId:s.Duty)];
    }
    private void ShowEfficiency(ObsidianCanvas c,Journal j,Session s)
    {
        long tick=Environment.TickCount64;
        if (computed==null || tick>=measured)
        {
            computed=Efficiency.Measure(j,s,Clock());
            measured=tick+1000;
        }
        var r=computed;
        Heading(c,"Farm efficiency","Clock includes wipes, breaks and re-entry. Review old reward data in Run log.",165);
        if (c.Button("return","Back",c.Width-150,10,148,43)) performance=null;
        Metric(c,108,0,"Hours",r.Hours?.ToString("0.00")??"—");
        Metric(c,108,1,"Clears / hour",r.RunsPerHour?.ToString("0.0")??"—");
        Metric(c,108,2,"Gap · min",r.IntervalMinutes?.ToString("0.0")??"—");
        var b=Card(c,230,293,"Recorded outcomes",ObsidianIcon.Star);
        Line(b,93,"Drop rate",r.DropRate is {} pct?$"{pct:0.#}% of {s.Reviewed} known":"Unknown");
        Line(b,132,"Unreviewed",$"{r.Unknown} omitted",Silver);
        Line(b,171,"Current streaks",$"{s.Streak} no drop · {s.WithoutWin} no win");
        Line(b,210,"This session best",Time(r.Best??0));
        Line(b,249,"Prior duty best",Time(r.PriorBest??0),Silver);
        b=Card(c,540,353,"Exchange forecast",ObsidianIcon.Clock);
        Line(b,92,"Estimated clears",s.Exchange.More?.ToString()??"Need stock and yield");
        Line(b,132,"Estimated hours",r.HoursLeft?.ToString("0.00")??"Unknown");
        Line(b,172,"Typical session",r.MeanSession is {} mean?$"{mean:0.00} h":"Need closed sessions",Silver);
        Line(b,212,"Estimated sessions",r.SessionsLeft?.ToString()??"Unknown");
        b.Text($"Based on {r.Sample} clears for duty #{s.Duty}. Stock and yield are from Exchange.",18,257,18,b.Width-36,Silver);
        if (b.Button("lookup","Find reward vendors",18,285,b.Width-36,43))
        {
            bool opened=false;
            try
            {
                var gate=ipc?.GetIpcSubscriber<uint,bool>(SentinelCore.Ipc.Production.VendorSearch);
                if(gate?.HasFunction!=true)gate=ipc?.GetIpcSubscriber<uint,bool>("Sentinel.SentinelExchange.Lookup.v1");
                if (s.RewardItemId>0 && gate?.HasFunction==true) opened=gate.InvokeFunc((uint)s.RewardItemId);
            }catch{}
            if (!opened) Tell("Select a reward item ID and check Exchange availability.");
        }
        var history=Card(c,916,266,"Compare prior sessions on this duty",ObsidianIcon.History);
        Line(history,89,"Prior clears / hour",r.HistoricalPace is {} speed?$"{speed:0.00} · {r.PriorSessions} sessions":"No comparison");
        Line(history,132,"Pace change",r.RunsPerHour is {} recent && r.HistoricalPace>0?
            $"{100*(recent/r.HistoricalPace.Value-1):+0.0;-0.0;0}%":"Unknown");
        Line(history,174,"Prior drop rate",r.PriorDropRate is {} rate?$"{rate:0.#}% · {r.PriorReviews} known":"No matching reward ID");
        history.Text("Pace includes all rewards. Drop comparisons require the same reward item ID.",18,220,18,history.Width-36,Silver);
        float y=1205;
        if (j.Active==s)
        {
            c.Text("Party checklist · Confirm individual slots after each award",4,y+14,21,c.Width-8,Ink,true);
            y+=52;
            if (c.Button("party",$"Party objective · {s.GoalCount} people",4,y,c.Width-8,42))
            {s.GoalCount=(s.GoalCount+1)%9;Changed();}
            y+=64;
            for(int i=1;i<=s.GoalCount;i++)
            {
                if (c.Button("person"+i,$"Member {i} · "+(s.PartyDone.Contains(i)?"Received":"Still needs reward"),
                    4,y,c.Width-8,40,color:s.PartyDone.Contains(i)?Mint:Silver))
                {
                    if(!s.PartyDone.Add(i)) s.PartyDone.Remove(i);
                    Changed();
                }
                y+=48;
            }
            if (c.Button("allow",j.ShareWithDuo?"Stop sharing farm progress with Duo":"Allow Duo to read farm progress",4,y,c.Width-8,42))
            {j.ShareWithDuo=!j.ShareWithDuo;Changed();refreshPartner=0;other=null;}
            y+=63;
            c.Text("Duty, clears, mount ID and token counts only. Duo has separate friend controls.",4,y,18,c.Width-8,Silver);
            y+=40;
            if (j.ShareWithDuo && tick>=refreshPartner)
            {
                other=null; refreshPartner=tick+3000;
                try
                {
                    var gate=ipc?.GetIpcSubscriber<string>("Sentinel.SentinelDuo.PartnerFarm.v1");
                    if(gate?.HasFunction==true && gate.InvokeFunc() is {Length:>0 and <=512} json)
                        other=JsonSerializer.Deserialize<ProgressFact>(json);
                }catch{}
            }
            if(j.ShareWithDuo)
            {
                c.Text(other!=null && other.Duty==s.Duty ? $"Friend · {other.Clears} clears · tokens {other.Held?.ToString()??"?"}/{other.Goal?.ToString()??"?"}" :
                    "No matching shared duty",4,y,20,c.Width-8,Silver);
                y+=36;
            }
        }
        int left=s.RemainingMembers;
        c.Text(s.GoalCount==0?"No party checklist":$"{left} of {s.GoalCount} still need this reward",4,y,20,c.Width-8,Mint);y+=30;
        if(c.Button("issue","Report Issue",4,y,200,42) && ipc!=null && !PlanningPort.Report(ipc,"SentinelFarms"))Tell("Rewind unavailable.");
        End(c,y+64);
    }
}
