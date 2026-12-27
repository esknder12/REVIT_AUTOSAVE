using System;
using System.Collections.Generic;
using System.Threading;
using SafeSave.Core.Services;

namespace SafeSave.Engine
{
    /// <summary>
    /// Background ticker (spec: Scheduler). It lives on a thread-pool timer and
    /// must NEVER call the Revit API: it only reads pure schedule snapshots from
    /// the tracker and invokes a callback, which raises an ExternalEvent.
    /// Keeping the cadence at one second makes the status countdown smooth.
    /// </summary>
    public class SchedulerService : IDisposable
    {
        private readonly DocumentTracker _tracker;
        private readonly Action<string, bool, bool> _onDue;
        private Timer _timer;
        private int _ticking;

        /// <summary>Raised every tick (any thread) so the panel can refresh its countdown.</summary>
        public event Action Ticked;

        public SchedulerService(DocumentTracker tracker, Action<string, bool, bool> onDue)
        {
            _tracker = tracker;
            _onDue = onDue;
        }

        public void Start()
        {
            if (_timer == null)
            {
                _timer = new Timer(Tick, null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
            }
        }

        public void Stop()
        {
            Timer timer = Interlocked.Exchange(ref _timer, null);
            if (timer != null)
            {
                timer.Dispose();
            }
        }

        public void Dispose()
        {
            Stop();
        }

        private void Tick(object state)
        {
            if (Interlocked.Exchange(ref _ticking, 1) == 1)
            {
                return; // previous tick still running; skip this one
            }
            try
            {
                DateTime now = DateTime.Now;
                foreach (string key in _tracker.SnapshotKeys())
                {
                    ScheduleInput input = _tracker.GetScheduleInput(key);
                    if (input == null) continue;
                    DueDecision decision = DueCalculator.Evaluate(input, now);
                    if ((decision.SaveDue || decision.SyncDue) && _onDue != null)
                    {
                        _onDue(key, decision.SaveDue, decision.SyncDue);
                    }
                }

                Action ticked = Ticked;
                if (ticked != null)
                {
                    ticked();
                }
            }
            catch
            {
                // The scheduler must survive anything the tracker throws at it.
            }
            finally
            {
                Interlocked.Exchange(ref _ticking, 0);
            }
        }
    }
}
