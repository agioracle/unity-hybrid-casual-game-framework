# S01–S70 验收证据索引

这是原方案全部场景的追踪表，不是用“找到一个测试名”宣称完整场景穷尽通过。L=本地故障/生命周期回归已有证据；R=本地内核和参考协议已有证据，真实平台/后端/渠道部分仍阻塞；C=契约 1.0 兼容性冻结已有 CI 证据，不表示生产发布批准；P=部分验证；B=缺少外部验收条件。

详细原始结果见[当前实施状态](RELIABILITY_IMPLEMENTATION_STATUS.zh-CN.md)。下列名称是 XML 用例、Python 测试或明确的编译/组合检查入口。模拟存储故障验证提交语义，不能代替实际设备耐久性；模拟渠道/参考身份不能证明商店归属或退款正确。开发者工具验证只覆盖已记录的实际交互。

| 场景 | 证据入口/用例 | 边界 |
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

S54 已验证窗口取消与代次保护，主线程断言已实现；尚未在选定生产 SDK 的错误线程回调中验收。真实环境任务的进入条件见支持矩阵，不将这些项改成 NotApplicable。
