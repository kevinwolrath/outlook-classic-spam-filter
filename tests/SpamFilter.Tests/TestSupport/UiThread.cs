using System;
using System.Collections.Concurrent;
using System.Threading;
using SpamFilter.Core.Processing;

namespace SpamFilter.Tests.TestSupport
{
    /// <summary>A dedicated single thread with a message loop, standing in for Outlook's STA UI thread.</summary>
    public sealed class UiThread : SynchronizationContext, IMailboxDispatcher, IDisposable
    {
        private readonly BlockingCollection<Action> _queue = new BlockingCollection<Action>();
        private readonly Thread _thread;

        public UiThread()
        {
            _thread = new Thread(Run) { IsBackground = true, Name = "Simulated Outlook UI thread" };
            _thread.Start();
            while (ThreadId == 0) Thread.Sleep(1);
        }

        public int ThreadId { get; private set; }

        private void Run()
        {
            SetSynchronizationContext(this);
            ThreadId = Environment.CurrentManagedThreadId;
            foreach (var action in _queue.GetConsumingEnumerable())
            {
                try
                {
                    action();
                }
                catch (Exception)
                {
                    // Mirrors a UI loop: an exception in one callback does not stop the loop.
                }
            }
        }

        public override void Post(SendOrPostCallback d, object state) => _queue.Add(() => d(state));

        public void Post(Action action) => _queue.Add(action);

        public T Invoke<T>(Func<T> func)
        {
            if (Environment.CurrentManagedThreadId == ThreadId) return func();
            T result = default;
            Exception error = null;
            using (var done = new ManualResetEventSlim(false))
            {
                _queue.Add(() =>
                {
                    try
                    {
                        result = func();
                    }
                    catch (Exception ex)
                    {
                        error = ex;
                    }
                    finally
                    {
                        done.Set();
                    }
                });
                if (!done.Wait(TimeSpan.FromSeconds(60))) throw new TimeoutException("UI thread did not respond.");
            }
            if (error != null) throw new AggregateException(error);
            return result;
        }

        public void Dispose()
        {
            _queue.CompleteAdding();
            _thread.Join(TimeSpan.FromSeconds(5));
        }
    }
}
