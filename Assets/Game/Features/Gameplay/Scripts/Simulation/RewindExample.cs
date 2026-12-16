using System;
using HCGF.Core.Commands;
using UnityEngine;

namespace Game.Gameplay.Simulation
{
    /// <summary>Optional single-body example. Bind press/release to BeginPreview and FinishPreview.</summary>
    [RequireComponent(typeof(Rigidbody))]
    [DisallowMultipleComponent]
    public sealed class RewindExample : MonoBehaviour
    {
        private struct PoseFrame
        {
            public Vector3 Position, Velocity, Spin;
            public Quaternion Rotation;
        }

        [SerializeField] private Transform observer;
        [SerializeField, Min(0.1f)] private float seconds = 5f;
        private Rigidbody _body;
        private CommandHistory _commands;
        private bool _sealed;
        private bool _starting;
        private LocalHistory<PoseFrame> _history;
        private Forager _agent;
        private PoseFrame _origin;
        private bool _kinematic, _collisions;
        private RigidbodyInterpolation _interpolation;
        private float _step;
        private bool _paused;
        public bool Previewing => _history != null && _history.Previewing;
        public bool CanAct => isActiveAndEnabled && !_starting && !_sealed && !_paused && _history != null && _history.CanAct;
        public event Action<bool> PreviewChanged;
        public Func<Vector3, Quaternion, bool> CanOccupy { get; set; }

        private void OnEnable()
        {
            _body = GetComponent<Rigidbody>();
            _paused = _sealed = false;
            _commands = new CommandHistory();
            _agent = observer ? new Forager(observer, transform, 1, 0.5f) : null;
            InitializeHistory();
        }

        private void InitializeHistory()
        {
            _step = Time.fixedDeltaTime;
            int capacity = Mathf.Clamp(Mathf.CeilToInt(seconds / _step), 1, 10000) + 1;
            _history = new LocalHistory<PoseFrame>(_commands, capacity, Capture, Apply, false);
        }

        private PoseFrame Capture() => new PoseFrame
        {
            Position = _body.position, Rotation = _body.rotation,
            Velocity = _body.velocity, Spin = _body.angularVelocity
        };

        private void Apply(PoseFrame frame)
        {
            _body.position = frame.Position;
            _body.rotation = frame.Rotation;
        }

        private void FixedUpdate()
        {
            if (!_body || _paused || _sealed) return;
            if (_step != Time.fixedDeltaTime)
            {
                FinishPreview(false);
                InitializeHistory();
                return;
            }
            if (Previewing)
            {
                Apply(_history.Seek(_history.Offset + 1));
                return;
            }
            if (!CanAct) return;
            _agent?.Step(_step);
            _history.Record();
        }

        public bool BeginPreview()
        {
            if (!CanAct || !_body || !_history.Begin()) return false;
            _origin = Capture();
            _kinematic = _body.isKinematic;
            _collisions = _body.detectCollisions;
            _interpolation = _body.interpolation;
            _starting = true;
            try
            {
                _body.interpolation = RigidbodyInterpolation.None;
                _body.detectCollisions = false;
                _body.isKinematic = true;
                PreviewChanged?.Invoke(true);
                return Previewing;
            }
            catch (Exception startError)
            {
                // Reuse normal cancellation so physics is restored before notifying listeners.
                try { FinishPreview(false); }
                catch (Exception cancelError) { throw new AggregateException(startError, cancelError); }
                throw;
            }
            finally { _starting = false; }
        }

        public bool FinishPreview(bool commit)
        {
            if (!Previewing) return false;
            var resume = _origin;
            try
            {
                if (!commit || !_body || _history.Offset == 0) return false;
                var target = _history.Seek(_history.Offset);
                if (CanOccupy != null && !CanOccupy(target.Position, target.Rotation)) return false;
                if (!_history.Commit()) return false;
                resume = target;
                return true;
            }
            finally
            {
                _history.Cancel();
                if (_body)
                {
                    Apply(resume);
                    _body.isKinematic = _kinematic;
                    _body.detectCollisions = _collisions;
                    _body.interpolation = _interpolation;
                    if (!_kinematic)
                    {
                        _body.velocity = resume.Velocity;
                        _body.angularVelocity = resume.Spin;
                    }
                }
                _agent?.Refresh();
                PreviewChanged?.Invoke(false);
            }
        }

        public bool Execute(IUndoableCommand command) => CanAct && _history.Execute(command);
        public bool Undo() => CanAct && _history.Undo();
        public bool Redo() => CanAct && _history.Redo();

        public void SetPaused(bool paused)
        {
            _paused = paused;
            if (paused) FinishPreview(false);
        }

        public void Seal()
        {
            _sealed = true;
            SetPaused(true);
            _history?.Seal();
        }

        private void OnApplicationPause(bool paused) { if (paused) FinishPreview(false); }
        private void OnApplicationFocus(bool focused) { if (!focused) FinishPreview(false); }

        private void OnDisable()
        {
            Seal();
            _agent = null;
            _history = null;
            _commands = null;
            CanOccupy = null;
            PreviewChanged = null;
        }
    }
}
