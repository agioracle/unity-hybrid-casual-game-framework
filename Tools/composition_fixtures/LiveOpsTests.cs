using HCGF.Core;
using HCGF.Save;
using HCGF.Template.LiveOps;
using NUnit.Framework;
using VContainer;
namespace HCGF.Tests
{
    public sealed class LiveOpsCompositionTests
    {
        [Test] public void ClaimsCommitWithoutUiOrPlatformImplementation()
        {
            var b = new ContainerBuilder(); new CoreInstaller().Install(b); CompositionSave.Install(b);
            new CheckInInstaller(new CheckInSettings()).Install(b); new QuestInstaller(new QuestSettings { dailyQuests = new[] { new QuestDefinition { id = "play", target = 1 } } }).Install(b);
            using var root = b.Build(); var save = root.Resolve<ISaveService>(); save.LoadAll();
            var batch = save.BeginBatch(); Assert.IsTrue(root.Resolve<ICheckInService>().PrepareClaim(batch, out var day)); Assert.AreEqual(1, day); Assert.IsTrue(save.Commit(batch).ToOperationResult().Succeeded);
            var quests = root.Resolve<IQuestService>(); quests.Advance("play"); batch = save.BeginBatch(); Assert.IsTrue(quests.PrepareClaim(batch, "play")); Assert.IsTrue(save.Commit(batch).ToOperationResult().Succeeded);
        }
    }
}
