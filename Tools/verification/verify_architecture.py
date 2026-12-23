"""Repeatable source controls. No Unity Editor process or writes to an authoring project."""
import argparse
import json
from pathlib import Path
import platform
import shutil
import subprocess
import sys
import tempfile
import time
import xml.etree.ElementTree as ET

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent))
from creation.generator import generate, project_plan
from manage_modules import manage
from verification.common.reports import control_digest, digest, evidence_root, lost_ack_diagnosis, test_result
from verification.common.unity import ROOT, UNITY

from verification.architecture.composition import PROFILES, check_selection
from verification.verify_combinations import CASES, CONTROL_INPUTS as MATRIX_INPUTS
from verification.verify_sample import CONTROL_INPUTS as SAMPLE_INPUTS

SIMULATION = 'Samples/Assets/Game/Features/Gameplay/Scripts/Simulation/'

# Expected values live in these assertions, never inferred from a successful test count.
CONTROLS = {
    'merge': ['HCGF.Tests.MergeTests.MergeUndoAndReloadOneCheckpoint',
              'HCGF.Tests.MergeTests.UnequalPairCannotChangeBoardOrUndoHistory',
              'HCGF.Tests.MergeTests.RowBoundaryIsNotAnAdjacentPair'],
    'iaa': ['HCGF.Tests.RunnerTests.CrashAndReviveOnceAtLastCheckpoint',
            'HCGF.Tests.IaaCompositionTests.AnonymousAdsAndEntitlementsWorkWithoutPurchaseOrCloudImplementation'],
    'online': ['HCGF.Tests.OnlineCompositionTests.AccountSaveSubstitutionSurvivesLostReceiptSwitchAndRestart(False)',
               'HCGF.Tests.OnlineCompositionTests.AccountSaveSubstitutionSurvivesLostReceiptSwitchAndRestart(True)'],
    'hybrid': ['HCGF.Tests.IdleTests.OfflineProductionRewardedBonusAndPermanentNoAds',
               'HCGF.Tests.IdleTests.HarvestSurvivesClockRollbackAndRepeatedLogin',
               'HCGF.Tests.HybridCompositionTests.AdsPurchasesAndCloudComposeWithoutImplicitOnlineRequests'],
    'EditMode': ['Game.Tests.ResultClickTests.Cookbook_AllFiveOutcomes',
                 'Game.Tests.ConfigPolicyTests.ResultAdPolicyUsesLocalPlatformAndVersionedOverrides',
                 'Game.Tests.GameEditModeTests.Result_RunTicketSurvivesFailedCommitButCannotCrossRestartResetOrReplacement',
                 'Game.Tests.ConfigPolicyTests.Policy_RejectsEmbeddedTerminatorsAndKeepsLegacyIntegerSyntax',
                 'Game.Tests.GameEditModeTests.Policy_PreviousLegacyClaimKeepsFirstIssuedTicket',
                 'Game.Tests.GameEditModeTests.Promise_ReceiptWithoutProjectionCannotInventPriceOrPayAgain',
                 'Game.Tests.GameEditModeTests.Promise_PartialLegacyHistoryDoesNotReopenAnOldId',
                 'Game.Tests.GameEditModeTests.Promise_FailedProviderCannotAuthorizeReplay',
                 'Game.Tests.GameEditModeTests.Promise_DefiniteRefusalCanRetryButCannotReprice',
                 'Game.Tests.GameEditModeTests.Promise_RecoveryWorksWhenAnotherSaveBlockedTheFirstDraft',
                 'Game.Tests.GameEditModeTests.Promise_OriginalIdCanRecoverAfterReplacementAndStop',
                 'Game.Tests.GameEditModeTests.Promise_StaleSessionCannotReadOrReservePreviousOwnersQuote',
                 'HCGF.Template.Tests.MonetizationReliabilityTests.Reward_RecoveryOnlyCannotShowOrReplaceAnObservedPlan',
                 'Game.Tests.GameEditModeTests.Promise_UnpricedV5MustNotRedispatch',
                 'Game.Tests.GameEditModeTests.Promise_RestartReplayAndRefusalUseIndependentSnapshots',
                 'Game.Tests.GameEditModeTests.Promise_ImportsRespectAmountThenRateThenKnownRevision',
                 'Game.Tests.GameEditModeTests.Promise_ConfirmationMustMatchAndCommitBeforeDisplay',
                 'Game.Tests.GameEditModeTests.Promise_InterruptedDispatchIsNotProofAndCannotReplayAfterReset',
                 'Game.Tests.GameEditModeTests.Promise_AdapterExceptionLeavesOriginalOperationPending',
                 'Game.Tests.GameEditModeTests.Promise_OverflowKeepsBaseAndDisablesBonusAcrossRestart',
                 'Game.Tests.GameEditModeTests.Policy_ReloadedPromiseIgnoresLiveQuoteAndNeverRepeatsClaim',
                 'Game.Tests.GameEditModeTests.Policy_LegacyReadFailureDoesNotBypassStop',
                 'Game.Tests.GameEditModeTests.Policy_IndeterminateSettlementPublishesOriginalRateOnlyOnRecovery',
                 'Game.Tests.GameEditModeTests.Policy_CaptureRejectsProgressReplacementAndSupportsTypedAdapters',
                 'Game.Tests.GameEditModeTests.Policy_RejectsChangedOwnerDuringAndAfterCapture',
                 'HCGF.Tests.FrameworkEditModeTests.RemoteOnly_NoTableServicesOrAutomaticFetch',
                 'HCGF.Tests.FrameworkEditModeTests.RemoteConfig_InvalidBatchDoesNotPublishAndNonFiniteValuesUseFallback',
                 'HCGF.Tests.PurchaseReliabilityTests.Purchase_ConfirmationLossAndRestartNeverRepeatGrant',
                 'Game.Tests.GameEditModeTests.Result_V3UpgradePreservesLastClaimAndRejectsReplayAfterAnotherResult',
                 'Game.Tests.GameEditModeTests.Result_AdClaimAndQuestPersistOnceAcrossWindowReopenAndRestart',
                 'Game.Tests.GameEditModeTests.Result_MissingQuestDependencyFailsBeforeDispatch',
                 'Game.Tests.GameEditModeTests.Result_LostAcknowledgementRestartsWithOneCompleteReward',
                 'Game.Tests.GameEditModeTests.Decision_RejectsChangedOwnerResetAndStaleResult',
                 'Game.Tests.GameEditModeTests.Decision_PreservedReceiptBlocksRewardAndInterstitialAfterReset',
                 'Game.Tests.GameEditModeTests.Decision_UnknownInterstitialReadinessCannotDispatch',
                 'HCGF.Tests.AdsReliabilityTests.SelectedLegacyFacadeDoesNotInheritAnotherServicesProbe',
                 'HCGF.Tests.AdsReliabilityTests.Decision_FinalGuardRunsAfterAudioAndReleasesSlotWithoutImpression',
                 'HCGF.Tests.AdsReliabilityTests.FirstInterstitialHasNoSyntheticCooldown',
                 'HCGF.Tests.AdsReliabilityTests.InterstitialReadinessCannotReenterTheDisplaySlot',
                 'HCGF.Tests.AdsReliabilityTests.InterstitialProbeCanStopDispatchAndCannotLeakSlotOnException',
                 'HCGF.Tests.AdsReliabilityTests.BootInitializesTheExactProviderUsedForDisplay',
                 'HCGF.Tests.AdsReliabilityTests.InterstitialCancellationKeepsSlotAndAudioUntilHostClose',
                 'HCGF.Tests.AdsReliabilityTests.CancelledInterstitialDoesNotStartAnImpression',
                 'HCGF.Tests.AdsReliabilityTests.DirectInterstitialBypassesOnlyPlatformCooldown',
                 'Game.Tests.GameEditModeTests.PostLevel_UsesSettledStageAndSkipsClaimedOutcomeAcrossRestart',
                 'HCGF.Template.Tests.MonetizationReliabilityTests.InterstitialCloseAfterUiCancellationStillStartsLocalCooldown',
                 'HCGF.Template.Tests.MonetizationReliabilityTests.Decision_LegacyFacadeHonorsGuardWithoutBlockingEarnedSettlement',
                 'HCGF.Template.Tests.MonetizationReliabilityTests.Decision_PreviousSettlementCannotReplaceNewRewardEligibility',
                 'HCGF.Template.Tests.MonetizationReliabilityTests.Decision_ReadinessCannotDisplayOnAnUnguardedFacade',
                 'HCGF.Template.Tests.MonetizationReliabilityTests.Decision_BusyRewardCannotAdvertiseAnotherClaim',
                 'HCGF.Template.Tests.MonetizationReliabilityTests.Decision_OverflowDoesNotMaskExplicitPlanRejection',
                 'HCGF.Template.Tests.MonetizationReliabilityTests.Decision_StopDuringGuardCaptureCannotStartALegacyAd',
                 'HCGF.Template.Tests.MonetizationReliabilityTests.Decision_ProbingAfterRollbackDoesNotExtendCooldownOrConsumeGameGate',
                 'HCGF.Template.Tests.MonetizationReliabilityTests.InterstitialCancellationPreservesPolicyAndCooldownResults',
                 'HCGF.Template.Tests.MonetizationReliabilityTests.InterstitialGateCannotReenterWithAnotherPlacement',
                 'HCGF.Template.Tests.MonetizationReliabilityTests.InterstitialCancelledWaitStillOwnsCustomFacadeUntilDrain',
                 'HCGF.Template.Tests.MonetizationReliabilityTests.InterstitialCooldownSurvivesRewardWriteFailure',
                 'HCGF.Tests.BootContractTests.LateProgressCannotReplaceReadyOrNotifyAfterShutdown',
                 'HCGF.Tests.BootContractTests.RetryIgnoresPreviousProgressAndPublishesCurrentProgress',
                 'HCGF.Tests.BootContractTests.ShutdownDuringReadyNotificationPreventsEntry',
                 'HCGF.Tests.BootContractTests.ShutdownJoinsInFlightBootStepOnce',
                 'HCGF.Tests.SessionAndShutdownTests.FailedAsyncDrainCanRetryFromAwaitingContinuation',
                 'HCGF.Tests.BootContractTests.Timing_EntryAndBootUseOneAnonymousRequest',
                 'HCGF.Tests.FormatImportTests.Timing_InitialWriteAndResumedImportAreDistinct',
                 'HCGF.Tests.FrameworkEditModeTests.Timing_OffFullThrowAndRestartPreserveResults',
                 'HCGF.Tests.FrameworkEditModeTests.Timing_LostAckBlindControl',
                 'HCGF.Tests.FrameworkEditModeTests.Timing_RecoveryCannotCrossCaptureWindows',
                 'HCGF.Tests.FrameworkEditModeTests.Timing_PostCommitObserverFaultCannotSkipNextNotification',
                 'HCGF.Tests.FrameworkEditModeTests.Timing_CaptureAndEncodingFaultsPreserveCommittedState',
                 'HCGF.Tests.FrameworkEditModeTests.Snapshot_ConfirmedWriteNeverRequeriesAdapterToFinish',
                 'HCGF.Tests.FrameworkEditModeTests.Capture_RejectsRevisionChangeDuringFinalDraftDecode',
                 'HCGF.Tests.FrameworkEditModeTests.Capture_InheritedProjectionCustomCodecAndDraftIsolation',
                 'HCGF.Tests.FrameworkEditModeTests.ReplacementStoreRecoversSameCommitAndNeverWritesOnReadFailure',
                 'HCGF.Tests.FrameworkEditModeTests.SnapshotService_ModuleRemovalAndReinstallation_PreservesUnknownPayload',
                 'HCGF.Tests.FrameworkEditModeTests.SnapshotService_UnknownRecordSurvivesRecoveryResetAndWrongOwner',
                 'HCGF.Tests.FrameworkEditModeTests.UIService_CancelDuringHideOrOpenFailure_AlwaysCleansUpPresenterAndView',
                 'HCGF.Tests.FrameworkEditModeTests.GameObjectRental_OldCompletionCannotReturnNewRental',
                 'HCGF.Template.Tests.MonetizationReliabilityTests.Reward_UnpersistedObservationIsNotProofAfterProcessLoss',
                 'HCGF.Template.Tests.MonetizationReliabilityTests.Reward_StaleSaveCannotAuthorizePlaybackOrExposePreviousClaims',
                 'HCGF.Tests.AccountMigrationTests.Account_RejectedSwitchPreservesPreviouslyAuthenticatedOwner',
                 'HCGF.Tests.AccountMigrationTests.Migration_AbortedImportCannotTakeOverPendingLogin',
                 'HCGF.Tests.AccountMigrationTests.Migration_UnapprovedRemoteDataCannotReplaceGuest',
                 'HCGF.Tests.AccountMigrationTests.Migration_RejectedPreparationHasNoPhantomRecovery',
                 'HCGF.Tests.AccountMigrationTests.Migration_UnknownPreparedWriteDoesNotCallNetworkAndRecoversSameId',
                 'HCGF.Tests.PurchaseReliabilityTests.Purchase_ForeignChannelCannotRejectOriginalAttempt',
                 'HCGF.Tests.PurchaseReliabilityTests.Decision_StoreReadinessCannotInitiateAnOrder',
                 'HCGF.Tests.PurchaseReliabilityTests.Decision_OrderBudgetCannotReenterOrLeakReservation',
                 'HCGF.Tests.PurchaseReliabilityTests.Decision_ResetInsideCatalogCannotAuthorizeANewOrder',
                 'HCGF.Tests.PurchaseReliabilityTests.Purchase_MismatchedPendingItemCannotEraseObservedTransaction',
                 'HCGF.Tests.PurchaseReliabilityTests.Purchase_OwnerChangedByGrantNotificationCannotConfirm',
                 'HCGF.Tests.PurchaseReliabilityTests.Purchase_HistoricalLookupCannotGrantToReboundAccount',
                 'HCGF.Tests.PurchaseReliabilityTests.SaleStopDuringBudgetEvaluationNeverWritesOrDispatches',
                 'HCGF.Tests.AccountMigrationTests.Migration_TargetPreflightFailureLeavesSourceWritableAndDoesNotImport',
                 'HCGF.Tests.AccountMigrationTests.Migration_StaleGuestEpochCannotImportResetProgress',
                 'HCGF.Tests.AccountMigrationTests.Migration_CannotRecoverUnrelatedAmbiguousWrite',
                 'HCGF.Tests.AccountMigrationTests.Migration_UnreconciledCommercialHistoryCannotBeBypassedByGuestBinding',
                 'HCGF.Tests.CloudSaveTests.Cloud_ExplicitRemoteResolutionAppliesDataAndBaselineAtomically',
                 'HCGF.Tests.PurchaseReliabilityTests.CapacityHintCannotAuthorizeAnOversizedIntent',
                 'HCGF.Tests.PurchaseReliabilityTests.Purchase_OldAccountCallbackCannotWriteOrConfirmForNewAccount',
                 'HCGF.Tests.PurchaseReliabilityTests.Purchase_CancellingUiWaitDoesNotCancelOwnedFulfillment',
                 'HCGF.Template.Tests.MonetizationReliabilityTests.Reward_UiCancelledAfterStoreRewardStillCommits_WithoutTouchingUi'],
    'PlayMode': ['Game.Tests.PlayMode.GamePlayModeTests.Promise_FailedImpressionStaysClosedAfterReopen',
                 'Game.Tests.PlayMode.GamePlayModeTests.Promise_PopupShowsTotalAndRequiresChangedOfferConfirmation',
                 'Game.Tests.PlayMode.GamePlayModeTests.Policy_ReopenedClaimNeverUsesTodaysQuote',
                 'Game.Tests.PlayMode.GamePlayModeTests.Policy_IssuedRunFreezesUntilNextAttempt',
                 'HCGF.Tests.YooSceneLifecycleTests.ActualScene_CanceledLoadUnloads_ThenCanReloadAndShutdown',
                 'Game.Tests.PlayMode.GamePlayModeTests.PostLevel_FirstLossAndFirstWinGoHomeWithoutAds',
                 'Game.Tests.PlayMode.GamePlayModeTests.Decision_AdRemovalKeepsOptInAndPreventsForcedAds',
                 'Game.Tests.PlayMode.GamePlayModeTests.Decision_ConfirmedAdRemovalCannotBePurchasedTwice',
                 'Game.Tests.PlayMode.GamePlayModeTests.Decision_StaleShopConfirmationCannotCrossReset',
                 'Game.Tests.PlayMode.GamePlayModeTests.Decision_WalletCanFillBetweenQuoteAndProviderDispatch',
                 'Game.Tests.PlayMode.GamePlayModeTests.Decision_FinalCapacityUsesConfirmedMultiplier',
                 'Game.Tests.PlayMode.GamePlayModeTests.Decision_EarnedBonusWaitsForRoomWithoutRedispatch',
                 'Game.Tests.PlayMode.GamePlayModeTests.Decision_StopInsideFinalProviderProbePreventsBothAds',
                 'Game.Tests.PlayMode.GamePlayModeTests.Decision_RewardStopAtClickDoesNotFallBackOrLoseBaseCoins',
                 'Game.Tests.PlayMode.GamePlayModeTests.Decision_OfferNeedsSeparateShopConfirmationAndHonorsSalesStop',
                 'Game.Tests.PlayMode.GamePlayModeTests.PostLevel_SupersededTutorialCannotUseNextResultsEligibility',
                 'Game.Tests.PlayMode.GamePlayModeTests.PostLevel_LateCloseCannotNavigateAReopenedResult',
                 'Game.Tests.PlayMode.GamePlayModeTests.PostLevel_SecondContinueCannotLeaveBeforeHostClose',
                 'Game.Tests.PlayMode.GamePlayModeTests.PostLevel_UnavailableOrFaultedProviderStillReturnsHome',
                 'Game.Tests.PlayMode.GamePlayModeTests.PostLevel_KitChecksDoNotChangePlatformEntryPoints',
                 'Game.Tests.PlayMode.GamePlayModeTests.ShopWithoutProbeKeepsLegacyServiceAndShowsUnknown',
                 'Game.Tests.PlayMode.GamePlayModeTests.Sandbox_RestoresOnePurchaseAndSyncsWithoutChangingOfflineGame',
                 'Game.Tests.PlayMode.GamePlayModeTests.RewardedAd_RecoversAfterLeavingResultWithoutAnotherClick',
                 'Game.Tests.PlayMode.GamePlayModeTests.RewardedAd_LateProviderAfterCloseSettlesOnce',
                 'Game.Tests.PlayMode.GamePlayModeTests.Result_LateClaimCannotNavigateSupersededWindow',
                 'Game.Tests.PlayMode.GamePlayModeTests.Combat_RentalSurvivesPressureAndReusesAcrossResults',
                 'Game.Tests.PlayMode.GamePlayModeTests.BootScene_EndToEnd_FullHybridCasualLoop',
                 'Game.Simulation.Tests.SimulationTests.ForagerConsumesOnlyAtCooldownBoundaries',
                 'Game.Simulation.Tests.SimulationTests.ForagerLongDecisionIntervalStillLeavesAnIdleDecision'],
}

# Match parameterized cases by method, independent of NUnit's argument formatting.
EDIT_CASES = {
    'Game.Tests.ConfigPolicyTests.InvalidAdPolicyFallsBackToPlatform': 13,
    'HCGF.Tests.FrameworkEditModeTests.LocalTables_AreIndependentOfRemoteFailureAndRetry': 2,
    'Game.Tests.GameEditModeTests.Result_ClaimCannotMoveToAnotherOutcomeDuringPolicyRead': 3,
    'Game.Tests.GameEditModeTests.Result_ClaimRecoversAsOneBatchAcrossRestart': 2,
    'Game.Tests.GameEditModeTests.Decision_SelectsOneActionWithoutFallback': 8,
    'Game.Tests.GameEditModeTests.Decision_UnfulfillableBonusDoesNotDispatch': 2,
    'HCGF.Tests.BootContractTests.DependenciesMustCompleteBeforeReadersAndEntry': 2,
    'HCGF.Tests.AdsReliabilityTests.ModuleSelectionAndLiveReadinessAreIndependent': 4,
    'HCGF.Tests.AdsReliabilityTests.LateRewardCannotCompleteAnotherImpressionAfterObserverCancellation': 2,
    'HCGF.Tests.AccountMigrationTests.Migration_ConflictRequiresExplicitChoiceAndPreservesBothBalances': 2,
    'HCGF.Tests.AccountMigrationTests.AccountCompositionChecksDeclaredAndSelectedSave': 3,
    'HCGF.Tests.AccountMigrationTests.Migration_ProtectsUnsyncedTargetAndPendingOrders': 2,
    'HCGF.Tests.AccountMigrationTests.Migration_TargetEditedDuringImportIsNeverOverwritten': 2,
    'HCGF.Tests.AccountMigrationTests.Migration_RetryStagingOrBindingNeverReimports': 2,
    'HCGF.Tests.PurchaseReliabilityTests.ProductBudgetIsReservedBeforeDispatch': 4,
    'HCGF.Template.Tests.MonetizationReliabilityTests.InterstitialRewardAndRollbackUseOnlyKitCooldown': 2,
    'HCGF.Template.Tests.MonetizationReliabilityTests.InterstitialGateCannotOverrideNewDenial': 3,
    'HCGF.Tests.AdsReliabilityTests.InterstitialAudioObserverCanAbortBeforeDispatch': 2,
    'HCGF.Template.Tests.MonetizationReliabilityTests.OptionalRemoteSwitchCanOnlyRestrictLocalInterstitialPolicy': 2,
    'HCGF.Template.Tests.MonetizationReliabilityTests.OptionalCapacityNeverBypassesRealReservation': 2,
    'HCGF.Template.Tests.MonetizationReliabilityTests.Reward_AdaptersRecoverOriginalPlanWithoutRedispatch': 4,
    'HCGF.Template.Tests.MonetizationReliabilityTests.Reward_ResetDuringPlaybackDiscardsOldEpoch': 2,
    'HCGF.Tests.PurchaseReliabilityTests.NewSalesAndRecoveryHaveSeparateReadiness': 2,
    'HCGF.Tests.FrameworkEditModeTests.OfflineRegenClock_Boundaries': 8,
}


def check_inventory(sample, report):
    inventory = sample / 'core-inventory.json'
    if not inventory.is_file() or digest(inventory) != report.get('coreInventorySha256'):
        raise ValueError('Missing or modified Core inventory')
    contracts = [row for row in report['checks'] if row.get('step') == 'Contracts']
    if len(contracts) != 1 or contracts[0].get('status') != 'Passed':
        raise ValueError('Missing or failed contract check')
    counts = contracts[0]['coreTypes']
    types = json.loads(inventory.read_text())
    if (sum(counts.values()) != len(types) or
            any(sum(row['category'] == group for row in types.values()) != count for group, count in counts.items())):
        raise ValueError('Core inventory counts differ from the contract report')


def behaviors(combinations, sample):
    matrix = json.loads((combinations / 'report.json').read_text())
    desktop = json.loads((sample / 'report.json').read_text())
    if matrix['status'] != 'Passed' or not matrix.get('fullMatrix') or set(matrix['selected']) != set(CASES):
        raise ValueError('Require the full composition matrix')
    if desktop['status'] != 'Passed' or desktop.get('target') != 'desktop':
        raise ValueError('Require the desktop sample')
    for report, inputs, path in ((matrix, MATRIX_INPUTS, combinations), (desktop, SAMPLE_INPUTS, sample)):
        if report.get('inputsSha256') != control_digest(ROOT, inputs):
            raise ValueError(f'Stale or missing input fingerprint. Rerun the suite for {path}')
    results = {}
    for suite in [*CASES, 'EditMode', 'PlayMode']:
        directory, report, field = ((combinations, matrix, 'composition') if suite in CASES
                                    else (sample, desktop, 'step'))
        checks = [row for row in report['checks'] if row.get(field) == suite]
        xml = directory / (suite + '.xml')
        if len(checks) != 1 or checks[0].get('status') != 'Passed' or checks[0].get('exitCode') != 0:
            raise ValueError('Missing or failed check: ' + str(xml))
        if not xml.is_file() or checks[0].get('xmlSha256') != digest(xml):
            raise ValueError('XML differs from its run report: ' + str(xml))
        result = test_result(xml, 0)
        if result['status'] != 'Passed' or result['total'] != checks[0]['total']:
            raise ValueError('Incomplete tests: ' + str(xml))
        cases = list(ET.parse(xml).iter('test-case'))
        if len(cases) != result['total'] or any(c.get('result') != 'Passed' for c in cases):
            raise ValueError('Inconsistent case counts: ' + str(xml))
        if suite == 'EditMode':
            for method, count in EDIT_CASES.items():
                matches = {c.get('fullname') for c in cases if c.get('fullname', '').startswith(method + '(')}
                if len(matches) != count:
                    raise ValueError(f'{xml}: expected {count} distinct cases of {method}')
                for name in sorted(matches):
                    # A decimal or dotted key in NUnit's argument list is part of the case name.
                    results[method.rsplit('.', 1)[1] + name[len(method):]] = name
        for name in CONTROLS.get(suite, []):
            if sum(c.get('fullname') == name for c in cases) != 1:
                raise ValueError(f'{xml}: expected exactly one passing {name}')
            results[name.rsplit('.', 1)[1]] = name
    check_inventory(sample, desktop)
    return results


def kernel(work, logs):
    # Use the same compiler as verify_contracts, with an explicit allowlist instead of SDK globs.
    contents = UNITY.parents[1]
    dotnet = contents / 'NetCoreRuntime/dotnet'
    bcl = contents / 'NetCoreRuntime/shared/Microsoft.NETCore.App/6.0.21'
    files = ['Packages/com.hcgf.framework/Runtime/' + source for source in (
        'Core/OperationResult.cs', 'UtilityAI/UtilityReasoner.cs', 'Rewind/RewindTimeline.cs',
        'Core/Time/OfflineRegenClock.cs')] + [SIMULATION + 'ForagerNeeds.cs']
    command = [str(dotnet), str(contents / 'DotNetSdkRoslyn/csc.dll'), '-nologo', '-noconfig', '-nostdlib',
               '-target:exe', '-out:Probe.dll', *['-r:' + str(p) for p in sorted(bcl.glob('*.dll'))],
               *[str(ROOT / f) for f in files], str(HERE / 'architecture/KernelProbe.cs')]
    (logs / 'compiler.json').write_text(json.dumps(command, indent=2))
    subprocess.run(command, cwd=work, check=True)
    (work / 'Probe.runtimeconfig.json').write_text(json.dumps({'runtimeOptions': {
        'tfm': 'net6.0', 'framework': {'name': 'Microsoft.NETCore.App', 'version': '6.0.21'}}}))
    replay = subprocess.run([str(dotnet), 'Probe.dll'], cwd=work, check=True, stdout=subprocess.PIPE, text=True)
    for name, symbol in [('UnityEngine', 'UnityEngine.Time'), ('VContainer', 'VContainer.IContainerBuilder')]:
        source = work / (name + '.cs')
        source.write_text('class Invalid { System.Type Dependency => typeof(' + symbol + '); }')
        failed = subprocess.run(command + [str(source)], cwd=work, capture_output=True, text=True)
        (logs / (name + '.txt')).write_text(failed.stdout + failed.stderr)
        if not failed.returncode or not any(source.name in line and 'CS0246' in line and name in line
                                            for line in failed.stdout.splitlines()):
            raise ValueError('Unexpected dependency control: ' + name)
    trace = json.loads(replay.stdout)
    if trace['checkpoint'] != trace['frames'][trace['checkpointTick'] - 1]:
        raise ValueError('Replay evidence does not match the checkpoint')
    return files, trace


def capture(work, logs):
    plans = {}
    for case, (config, ids) in PROFILES.items():
        plan = project_plan('com.test.arch', ids, platform='Shared', config=config)
        check_selection(case, plan)
        game = generate(work / case, plan)
        folder = logs / case
        folder.mkdir()
        scripts = game / 'Assets/Game/Bootstrap'
        for path in scripts.glob('*.cs'):
            shutil.copyfile(path, folder / path.name)
        plans[case] = dict(plan=plan, scripts={p.name: digest(p) for p in sorted(folder.glob('*.cs'))})
    # Customize a disposable offline game. Keep source business files untouched during installation.
    game = work / 'ads-only'
    entry = game / 'Assets/Game/Bootstrap/GameEntry.cs'
    entry.write_text(entry.read_text() + '\n// Studio customization retained on installation.\n')
    shutil.copyfile(entry, logs / 'custom-entry.cs')
    files = [entry, entry.with_suffix('.cs.meta'), game / 'Assets/Game/Scenes/Boot.unity',
             game / 'Assets/Settings/FrameworkSettings_App.asset']
    before = [digest(p) for p in files]
    additions = ['iap', 'entitlements', 'cloud']
    preview = manage(game, additions)
    manage(game, additions, preview['token'])
    if None in before or before != [digest(p) for p in files]:
        raise ValueError('Modified custom game, GUID, Boot scene or settings')
    return plans


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--combinations', type=Path)
    parser.add_argument('--sample', type=Path)
    args = parser.parse_args()
    if bool(args.sample) != bool(args.combinations):
        parser.error('Supply both Unity evidence directories or neither')
    logs = evidence_root(ROOT) / ('architecture-' + str(time.time_ns()))
    logs.mkdir(parents=True)
    print('Evidence:', logs)
    report = {'status': 'Failed', 'platform': platform.platform(), 'unityEvidence': 'NotRun'}
    try:
        report['inputs'] = {path: digest(ROOT / path) for path in (
            'Packages/packages-lock.json', 'ProjectSettings/ProjectVersion.txt', 'Tools/creation/game_modules.json',
            'Tools/verification/contracts/api-baseline.json', 'Tools/creation/generator.py', 'Tools/creation/game_plan.py',
            'Tools/manage_modules.py', 'Tools/verification/verify_architecture.py',
            'Tools/verification/architecture/core_inventory.py',
            'Tools/verification/architecture/KernelProbe.cs', 'Tools/verification/architecture/composition.py',
            'Samples/Assets/Game/Tests/Editor/ResultRewardTests.cs', SIMULATION + 'Forager.cs', SIMULATION + 'ForagerNeeds.cs',
            *[str(p.relative_to(ROOT)) for folder in ('Tools/tests/compositions', 'Packages/com.hcgf.framework/Runtime',
                                                     'Assets/Template/Modules', 'Tools/creation/templates/Game')
              for p in sorted((ROOT / folder).rglob('*')) if p.suffix in ('.cs', '.asmdef', '.in')])}
        if None in report['inputs'].values():
            raise ValueError('Missing architecture control source')
        with tempfile.TemporaryDirectory() as tmp:
            work = Path(tmp).resolve()
            report['kernel'], report['replay'] = kernel(work, logs)
            runs = []
            for iteration in ('first', 'repeat'):
                folder = logs / iteration
                folder.mkdir()
                (work / iteration).mkdir()
                runs.append(capture(work / iteration, folder))
            if runs[0] != runs[1]:
                raise ValueError('Unstable plans or registration sources')
            report['profiles'] = runs[0]
        if args.sample:
            report['controls'] = behaviors(args.combinations, args.sample)
            report['lostAckDiagnosis'] = lost_ack_diagnosis(args.sample / 'EditMode.xml')
            # Identify the four A04 consumers independently of the physical composition names.
            report['consumers'] = {
                genre: sorted(test for test in report['controls'].values() if test.startswith(prefix))
                for genre, prefix in {
                    'merge': 'HCGF.Tests.MergeTests.', 'idle': 'HCGF.Tests.IdleTests.',
                    'runner': 'HCGF.Tests.RunnerTests.',
                    'combat': ('Game.Tests.GameEditModeTests.Result_', 'Game.Tests.PlayMode.GamePlayModeTests.Result_',
                               'Game.Tests.PlayMode.GamePlayModeTests.Combat_', 'Game.Tests.PlayMode.GamePlayModeTests.RewardedAd_',
                               'Game.Tests.PlayMode.GamePlayModeTests.BootScene_'),
                }.items()
            }
            if not all(report['consumers'].values()):
                raise ValueError('Missing A04 consumer evidence')
            report['unityEvidence'] = [str(args.combinations.resolve()), str(args.sample.resolve())]
            report['evidenceHashes'] = {str(p.parent.name + '/' + p.name): digest(p)
                                        for folder in (args.combinations, args.sample)
                                        for p in [folder / 'report.json', *sorted(folder.glob('*.xml'))]}
            report['evidenceHashes'][args.sample.name + '/core-inventory.json'] = digest(args.sample / 'core-inventory.json')
        report['status'] = 'Passed'
    finally:
        (logs / 'report.json').write_text(json.dumps(report, indent=2) + '\n')
    print(report['status'])


if __name__ == '__main__':
    main()
