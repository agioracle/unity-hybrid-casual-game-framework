using System;
using HCGF.Core.Identity;
using HCGF.Core.Storage;
using HCGF.Save;
using UnityEngine;

namespace HCGF.Cloud
{
    /// <summary>One shared durable active-owner pointer for ordinary switches and anonymous imports. Never stores credentials.</summary>
    public sealed class ActiveAccountBinding
    {
        internal SnapshotJournal Journal { get; private set; }
        private readonly ISaveSnapshotStore _store;
        private readonly string _key;
        [UnityEngine.Scripting.Preserve]
        public ActiveAccountBinding(ISaveSnapshotStore store, SaveSettings settings)
        { _store = store ?? throw new ArgumentNullException(nameof(store)); _key = settings?.integritySalt ?? throw new ArgumentNullException(nameof(settings)); }
        internal void Open(SaveScope local)
        {
            if (Journal != null) return;
            var journal = new SnapshotJournal(_store, new SaveScope(local.GameId, local.PlatformId, "binding:" + local.StorageId), _key);
            journal.Load();
            if (journal.RecoveryRequired) throw new InvalidOperationException("Account binding requires recovery.");
            Journal = journal;
        }
        public void Restore(IPlayerSessionController session, SaveService save) => Restore(session, (ISaveService)save);
        internal void Restore(IPlayerSessionController session, ISaveService save)
        {
            if (Journal != null) return;
            var local = session.Current;
            if (!local.IsReady || save.IsLoaded) throw new InvalidOperationException("Restore account binding between Session and Save boot steps.");
            Open(local.Scope);
            var entry = Journal.Committed?.recovery.Find(r => r.kind == "hcgf.account-migration" && r.id == "binding");
            if (entry == null) return;
            var record = JsonUtility.FromJson<ActiveAccountRecord>(entry.payload);
            if (record == null || record.version != 1 || string.IsNullOrWhiteSpace(record.owner) || string.IsNullOrWhiteSpace(record.migrationId))
                throw new InvalidOperationException("Invalid active-account record.");
            var transition = session.BeginTransition();
            // Durable ownership is not authentication. A fresh provider proof is required for online work.
            session.CompleteTransition(transition, new SaveScope(local.Scope.GameId, local.Scope.PlatformId, record.owner), false);
        }
        internal SaveCommitResult CommitOwner(SaveScope target, string operationId)
        {
            if (Journal == null) throw new InvalidOperationException("Account binding boot step was not run.");
            if (Journal.RecoveryRequired)
            {
                var pendingId = Journal.PendingCommitId;
                return new SaveCommitResult(RecoverOwner(target, operationId) ? SaveCommitStatus.Committed :
                    SaveCommitStatus.Indeterminate, pendingId);
            }
            var candidate = Journal.CreateCandidate();
            candidate.recovery.RemoveAll(r => r.kind == "hcgf.account-migration" && r.id == "binding");
            candidate.recovery.Add(new ProtectedSaveRecord { kind = "hcgf.account-migration", id = "binding",
                payload = JsonUtility.ToJson(new ActiveAccountRecord { owner = target.OwnerId, migrationId = operationId }) });
            return Journal.Commit(candidate);
        }

        internal bool RecoverOwner(SaveScope target, string operationId)
        {
            if (Journal.RecoveryRequired && Journal.RecoverPending().Status != SaveCommitStatus.Committed) return false;
            var entry = Journal.Committed?.recovery.Find(r => r.kind == "hcgf.account-migration" && r.id == "binding");
            var record = entry == null ? null : JsonUtility.FromJson<ActiveAccountRecord>(entry.payload);
            return record != null && record.version == 1 && record.owner == target.OwnerId && record.migrationId == operationId;
        }
    }
}
