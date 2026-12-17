# Generator 2.3 module plan

[简体中文](MODULES_23.zh-CN.md)

Framework `v0.1.3` uses generator `2.3`. Use the same generator for Create Game, Manage Modules and the ad-to-hybrid upgrade. [Module selection](INTRODUCTION.md) covers built-in capabilities, automatic dependencies and test commands.

## P1 · Stable structure and persistence

All new games retain Game.Core for shared contracts. None omits the manifest and tables. Accounts keep login, guest migration and historical purchase protection. Only Cloud save generates synchronization transport and a coordinator.

Ads read suppression policy and update reward history. The shared model in the Entitlements directory retains its save key, version, history guard and sync policy. Ads alone register no permanent grant writer, store or account.

## P2 · Select services independently

- Purchases and Cloud save require a platform-local Account. IAP alone grants simulated credits in the order SaveBatch. The no-ads product requires permanent entitlements. Replace simulations before production.
- Toast and Flying rewards install separately. Tables and translation services share one [JSON or Excel source](CONFIG_PIPELINE.md). Adding services does not export tables.
- Preview additions in [Manage Modules](INTRODUCTION.md). Preserve generatorVersion. Additions require the current generator version. Close targets before synchronization.

## P3 · Physical separation and compatibility

Only selected check-in and quest folders are copied. Both retain the shared assembly, GUIDs and day calculation. Remote values compile separately while public service names and assembly identities stay stable. The full preset retains combined installers. Embedded local-only builds can omit remote storage and combined installers. Remote-only builds can omit tables and asset dependencies. Wizard games retain framework package sources.

## Acceptance

Use the [QA commands](TROUBLESHOOTING_AND_QA.md) from a clean host. Check rejection, two purchases and restart in store, reload after additions in modules, and the macOS ad upgrade. Verify trimmed builds separately.

```sh
python3 Tools/verification/verify_combinations.py --case local-config --case iaa --case iap --case hybrid --case liveops
```
