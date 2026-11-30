using System;
using System.Threading;

namespace SpamFilter.Core.Processing
{
    /// <summary>Dispatches to the thread owning a <see cref="SynchronizationContext"/> (Outlook's UI thread in the add-in).</summary>
    public sealed class SynchronizationContextDispatcher : IMailboxDispatcher
    {
        private readonly SynchronizationContext _context;

        public SynchronizationContextDispatcher(SynchronizationContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public void Post(Action action)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            _context.Post(_ => action(), null);
        }
    }
}
