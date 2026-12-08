# S01–S70 acceptance evidence index

All original scenarios remain tracked. Finding one test name does not prove exhaustive scenario acceptance. L = local fault/lifecycle regression evidence; R = local kernel/reference-protocol evidence, with real platform/backend/channel acceptance still blocked; C = contract 1.0 compatibility freeze supported by CI, without production-release approval; P = partial verification; B = missing external acceptance prerequisites.

See [current implementation status](RELIABILITY_IMPLEMENTATION_STATUS.md) for original results. Names below identify XML tests, Python tests or explicit compilation/composition entry points. Simulated storage faults verify commit semantics, not device durability. Simulated channels/test identities do not prove store ownership/refunds. Developer-tool acceptance covers only recorded interactions.

| Scenario | Evidence entry/test | Boundary |
|---|---|---|
| S01 | MissingOrEmptyPrimary_UsesValidBackup; CorruptBothLegacySources | L |
| S02 | CommitsWholeSnapshotAndRestartsAtHighestGeneration; EveryAmbiguousBoundary | L |
| S03 | AmbiguousWriteFencesChangesAndRetriesExactCandidate; Batch_UnknownWrite | L |
| S04 | Save_ClearsOnlyCapturedRevision_AndRejectsReentrantCommit | L |
| S05 | PreparedRecord_RejectsChangedSources; ReadFailureIsNotAbsenceAndFutureVersionCannotFallback | L |
| S06 | SnapshotService_ResetPreservesWatermark; Cloud_OldSessionResponse | L |
| S07 | Domain_CheckInRewardAndFlagStayTogetherAcrossWriteFailure; Batch_AmbiguousRecovery | L |
| S08 | Batch_ConfirmedFailureAndStaleDraft; Batch_NotificationFailure | L |
| S09 | Purchase_PreflightRejectsMissingPlannerBindingOrAuthority; Purchase_UnverifiedResult | R |
| S10 | Purchase_ConcurrentRecoveryJoinsOriginalOwnerWithoutDuplicateGrant | R |
| S11 | Purchase_ConfirmationLossAndRestart; Purchase_CancellingUiWait | R |
| S12 | Purchase_DedupSurvivesMoreThanOneHundredOrders; Purchase_CustomSkuEntitlement | R |
| S13 | Pool_ClearDuringLoad; Pool_DisposeDuringLoad | L |
| S14 | GameObjectPool_CancelingOneCaller | L |
| S15 | ActualScene_CanceledLoadUnloads_ThenCanReloadAndShutdown; Scene_CanceledAdditiveRetainsFailedUnload | L |
| S16 | UI_FailedBindDisposesPresenterAndInstance; UI_BeginCloseCancelsOpenScope | L |
| S17 | FailedEntryCompensatesOnlyAcquiredResources; CleanupAttemptsEveryResourceAndRetainsFailuresForRetry; FSM_IndirectSelfWait | L |
| S18 | Cloud_ResponseLossAndRestartRepeatExactPersistedRequest | R |
| S19 | Cloud_LocalChangeWhileRequestInFlightStaysPendingUpload | R |
| S20 | Cloud_ExplicitRemoteResolutionAppliesDataAndBaselineAtomically; test_conflict_never_merges_or_overwrites_by_default | R |
| S21 | Cloud_OldSessionResponseCannotAcknowledgeNewOwner; IaaTests | R |
| S22 | FixedConsumer.cs; BootScene_EndToEnd_FullHybridCasualLoop; API contract 1.0 baseline | C |
| S23 | CustomDictionaryCodec_ModelSubclassAndLateRegistration; CustomPoolCanIssueRentalWithoutConcretePool; FixedConsumer.cs | C |
| S24 | FixedSerializedSettingsRetainScriptAndExplicitValues; verify_dependencies.py; Boot scene PlayMode | C |
| S25 | SnapshotService_ModuleRemovalAndReinstallation_PreservesUnknownPayload | L |
| S26 | verify_combinations.py: core; CoreOnlyContainerBootsWithoutPlatformUiOrPreset | L |
| S27 | verify_combinations.py: iaa; Iaa_DoesNotRegisterLegacyPurchaseAdapter | R |
| S28 | verify_combinations.py: iap, liveops, hybrid | L |
| S29 | MissingCapabilityFailsBeforeAnyServiceIsResolved; InitializationFailureAndShutdownHaveDistinctReadinessReasons | L |
| S30 | Migration_AppliedStagesTargetBeforeSwitch; HTTP import/restart acceptance | R |
| S31 | test_conflict_never_merges_or_overwrites_by_default; test_keep_remote_resolution_consumes_source_once | R |
| S32 | Migration_ResponseLossFreezesAcrossRestart; Account_ActivePointerFailureNeverExposesMixedOwners | R |
| S33 | Reward_OldOwnerCompletionCannotGrantOrPublish; Purchase_OldAccountCallback; Cloud_OldSessionResponse | R |
| S34 | test_import_source_cannot_fund_two_accounts; test_migration_id_cannot_change_target_or_payload | R |
| S35 | Account_LoginSwitchLogoutDoNotImportGuestAssets; GuestIdentityPersistsAndIsIsolatedByGameAndPlatform | R |
| S36 | Authority_ReceiptWriteFailureHasNoPartialMirror; test_consumption_and_effect_share_idempotent_transaction | R |
| S37 | PurchaseReadiness; LegacyTransactionIdsBlockNewPurchaseAndReplay; Purchase_DedupSurvivesMoreThanOneHundredOrders | R |
| S38 | FullEntitlementProjectionRevokesAndSurvivesRestart; HTTP authority refresh/revoke acceptance | R |
| S39 | OrdinaryCloudReplayCannotRestoreRevokedEntitlement; Migration_UnreconciledCommercialHistory | R |
| S40 | RELEASE_SUPPORT_MATRIX: minimum devices / real channels / budgets | B |
| S41 | Domain_InvalidBundleOverflowAndCancellationHaveNoEffects; Economy_AtomicBundleSpend | L |
| S42 | ShopRequiresExplicitFreePolicy; DuplicateOfferAndUnknownReward; Config_BatchFailure; RemoteConfig_InvalidBatch | L |
| S43 | Purchase_PreflightRejectsMissingPlannerBindingOrAuthority; HCGF006 semantic fixture | R |
| S44 | Reward_PreparationThrows; Reward_UiCancelledAfterStoreRewardStillCommits; Result_AdClaimAndQuestPersistOnce | L |
| S45 | SnapshotService_RepeatedLoadDoesNotDiscardDirtyProgress; SnapshotService_PreLoadAndDisposedWrites | L |
| S46 | PreparedRecord_RejectsChangedSourcesAndAmbiguousPrimaryBackupMapping; reset scope/epoch guards | L |
| S47 | SnapshotService_DefaultSerializerRejectsLossyDictionary; CustomDictionaryCodec_ModelSubclassAndLateRegistration | L |
| S48 | SnapshotService_ControlledMutationAndLegacyBypassAreGuarded; Save_ClearsOnlyCapturedRevision | L |
| S49 | ProductionAuditInspectsSelectedRegistration; UnselectedOnlineAdaptersDoNotBlockOfflineComposition | L |
| S50 | Registries_RejectImplicitReplacementAndMutationAfterResolution; Config_RejectsDuplicatesConcurrentLoadAndLateRegistration | L |
| S51 | UI_MissingRequiredArgsFailsBeforeAssetOrPresenterCreation; UI_FailedBind; HCGF007 semantic fixture | L |
| S52 | ValuePool_RejectsForeignDoubleAndStaleReturns; GameObjectRental_OldCompletionCannotReturnNewRental | L |
| S53 | Pool_RejectsForeignReturnAndActiveClear; ValuePool_RejectsDuplicateFactoryAndDropsFailedReturn; CustomPoolCanIssueRental | L |
| S54 | UI_BeginCloseCancelsOpenScope; MainThreadGuard at Save/Session/Config boundaries; channel callback thread acceptance pending | P |
| S55 | FSM_DirectLifecycleNavigationRejected; FSM_IndirectSelfWaitTimesOut; GameStateMachine_SequentialTransitions | L |
| S56 | Http_CredentialsNeverGoToForeignOrigin; Http_PublicExternalRequestsRemainAllowedAndCustomSecretsAreScoped | L |
| S57 | Http_CapturesCredentialsAndDestinationBeforeRetry; Cloud_ResponseLossAndRestartRepeatExactPersistedRequest | L |
| S58 | ContractCheck.SelfTest HCGF001–007; DiBoundaryValidator; Il2CppDiValidator | L |
| S59 | test_config_generation.py; actual bilingual cookbook compilation; Documentation_BilingualPairs | L |
| S60 | test_verify_minigames.py: locks, SDK/version, missing/skipped results, backups, timeout | L |
| S61 | Purchase_UnconfirmedIntentNeverDispatches; Purchase_IntentPrecedesDispatchAndGrantPrecedesConfirmation | R |
| S62 | Purchase_GlobalLocalBindingRejectsSecondOwner; test_concurrent_fulfillment_on_two_devices_grants_once | R |
| S63 | Purchase_DedupSurvivesMoreThanOneHundredOrdersAndProgressReset; SnapshotService_ProtectedPendingRecord | R |
| S64 | SnapshotService_ResetPreservesWatermark; SnapshotService_ModuleRemovalAndReinstallation | L |
| S65 | EveryAmbiguousBoundary_ResumesSameImportWithoutReapplyingDefaults; PreparedRecord_RejectsChangedSources | L |
| S66 | CommittedWatermark_BlocksReimportWhenSnapshotsAreMissingOrCorrupt | L |
| S67 | Cloud_ExplicitRemoteResolutionAppliesDataAndBaselineAtomically; schema policy upgrade tests | R |
| S68 | Cloud_MetadataAcknowledgementDoesNotCreateBusinessChange; Cloud_AmbiguousAcknowledgement; Cloud_LocalChangeWhileRequestInFlight | R |
| S69 | test_abort_before_import_creates_durable_tombstone; Migration_NotFoundNeverUnfreezesButPersistedAbortDoes | R |
| S70 | test_import_then_abort_keeps_applied_receipt_across_restart; test_import_abort_compete_on_independent_connections | R |

S54 verifies window cancellation/generations and implements main-thread assertions; wrong-thread callbacks from selected production SDKs are not accepted yet. Real-environment prerequisites remain in the support matrix rather than being relabeled NotApplicable.
