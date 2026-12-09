using System.Reflection;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Content;
using Chummer.Contracts.Session;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunDroneAttack11100Async(string contentRoot, string fixture)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            string directory = Directory.CreateTempSubdirectory("drone-play11100-").FullName;
            string? workspace = null, payload = null, recorded = null; long revision = 0;
            try
            {
                for (int pass = 0; pass < 2; pass++)
                {
                    using var gear = new LoadoutGear10819();
                    await using var runtime = new NativeRewardRuntime(contentRoot, retainedRuleSources: true,
                        beforeRunGearService: gear, retainedStateDirectory: directory);
                    gear.Inner = runtime.Services.GetRequiredService<ICharacterCareerGearEquipmentService>();
                    var client = DispatchProxy.Create<ISessionClient, DroneReplyLossProxy>();
                    var proxy = (DroneReplyLossProxy)client;
                    proxy.Inner = runtime.Services.GetRequiredService<ISessionClient>();
                    var journal = new Sr5LocalPlayJournal(Path.Combine(directory,"play-drone-journal"));
                    void Inject(string name,object value) => typeof(RunnerSessionCoordinator).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(runtime.Coordinator,value);
                    Inject("_localPlayClient",client); Inject("_localPlayJournal",journal);
                    Inject("_localPlayRuntime",runtime.Services.GetRequiredService<IActiveRuntimeStatusService>());
                    await runtime.Coordinator.InitializeAsync();
                    if(pass==0) {await runtime.LoadRunnerAsync(fixture);workspace=runtime.Id.Value;}
                    await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x=>x.Id.Value==workspace));
                    var before = new FileWorkspaceStore(directory).Get(new(workspace!)).Value!;
                    if(pass==0) {payload=before.Document.Content;revision=before.ContentRevision;}
                    Require(payload==before.Document.Content && revision==before.ContentRevision,"Saved input changed across reopen.");
                    var body=new VerticalStackLayout();
                    var type=typeof(PlayPage).Assembly.GetType("Chummer.Android.Native.Sr5LocalPlayPanel",true)!;
                    var panel=Activator.CreateInstance(type,[runtime.Coordinator,body,(Func<string,string,Task<bool>>)((_,_)=>Task.FromResult(true)),null])!;
                    await (Task)type.GetMethod("AppearAsync")!.Invoke(panel,[CancellationToken.None])!;
                    void Render()=>type.GetMethod("Render")!.Invoke(panel,null);
                    Render();
                    string Labels()=>string.Join(" | ",body.Children.OfType<Label>().Select(l=>l.Text));
                    Button Button(string id)=>body.Children.OfType<Button>().SingleOrDefault(b=>b.AutomationId=="sr5-local-play-"+id)
                        ?? throw new InvalidOperationException("Missing control "+id+": "+Labels());
                    Picker Picker(string id)=>body.Children.OfType<Picker>().Single(p=>p.AutomationId=="sr5-local-play-drone-"+id);
                    async Task Click(Button b)=>await JoinIssuedPageAsync(ui.BeginAsyncVoid(()=>((IButtonController)b).SendClicked()));
                    if(pass==1) Require(Labels().Contains(recorded!),"Fresh runtime did not retain the original dice note.");
                    await Click(Button("drone-read")); await Click(Button("drone-review"));
                    Require(!body.Children.OfType<Button>().Any(b=>b.AutomationId=="sr5-local-play-drone-roll"),"Equipped inferred running.");
                    var staleReview=Button("drone-review");
                    Picker("running").SelectedIndex=1;Picker("range").SelectedIndex=1;
                    await Click(staleReview);
                    Require(!body.Children.OfType<Label>().Any(l=>l.AutomationId=="sr5-local-play-drone-attack-blocker"),"Detached preview ran.");
                    await Click(Button("drone-review"));
                    Require(Labels().Contains("6 dice [Accuracy 7]"),Labels());
                    var roll=Button("drone-roll");
                    if(pass==0)
                    {
                        proxy.LoseNextReply=true;
                        proxy.LoseRecoveryReplies=true;
                        await Click(roll);
                        var owner=runtime.Coordinator.State.DisplayOwnerContext!.Value.Owner.NormalizedValue;
                        var pending=journal.ReadPending(owner,workspace!)!;
                        Require(pending is not null,"Lost response did not retain original dice request. Applies="+proxy.ApplyCount+" "+Labels());
                        recorded=pending!.Request().Events.Single().Payload["text"].StringValue!;
                        Require(recorded.Contains("pool 6") && recorded.Contains("Accuracy 7") && recorded.Contains("Dice ["),recorded);
                        roll.IsEnabled=true; // Exercise the retired callback even after its control was disabled.
                        await Click(roll);
                        Require(proxy.ApplyCount==1,"Detached or uncertain roll dispatched twice.");
                        Require(journal.ReadPending(owner,workspace!)!.RequestJson==pending.RequestJson,"Uncertainty changed original dice.");
                        proxy.LoseRecoveryReplies=false;
                        await Click(Button("recover"));
                        Require(journal.ReadPending(owner,workspace!) is null,"Original dice result did not reconcile.");
                        await Click(Button("reload"));
                        Require(Labels().Contains(recorded),"Recovered result omitted original dice note.");
                    }
                    else
                    {
                        type.GetMethod("Disappear")!.Invoke(panel,null);await Click(roll);
                        Require(proxy.ApplyCount==0,"Detached roll ran after disappearance.");
                    }
                    RequireSameRewardDocument(before,new FileWorkspaceStore(directory).Get(new(workspace!)).Value!);
                    type.GetMethod("Disappear")!.Invoke(panel,null);
                    Console.WriteLine("PASS drone managed page "+(pass==0?"preview/roll/lost-response/recover/no-repeat":"fresh-runtime retained result/detached controls")+"; source and ammunition unchanged");
                }
            }
            finally {Directory.Delete(directory,true);}
        });
    }
}

public class DroneReplyLossProxy : DispatchProxy
{
    public ISessionClient Inner = null!;
    public bool LoseNextReply;
    public bool LoseRecoveryReplies;
    public int ApplyCount;
    protected override object? Invoke(MethodInfo? method,object?[]? args)
    {
        if(method!.Name=="RecoverCharacterOperationAsync" && LoseRecoveryReplies)
            return Task.FromException<SessionApiResult<SessionPlayOperationResult>>(new IOException("Synthetic recovery interruption."));
        var result=method!.Invoke(Inner,args);
        if(method.Name=="ApplyLocalCharacterPatchesAsync")
        {
            ApplyCount++;
            if(LoseNextReply) {LoseNextReply=false;return Lose((Task<SessionApiResult<SessionOverlaySnapshot>>)result!);}
        }
        return result;
    }
    private static async Task<SessionApiResult<SessionOverlaySnapshot>> Lose(Task<SessionApiResult<SessionOverlaySnapshot>> task)
    {await task;throw new IOException("Synthetic lost local reply after application.");}
}
