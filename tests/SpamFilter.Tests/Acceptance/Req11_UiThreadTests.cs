using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SpamFilter.Core.Processing;
using SpamFilter.Tests.TestSupport;
using Xunit;

namespace SpamFilter.Tests.Acceptance
{
    /// <summary>REQ-11: classification does not block Outlook's UI thread.</summary>
    public class Req11_UiThreadTests
    {
        [Fact]
        public async Task Req11_ClassificationRunsOffTheMailboxThreadAndMovesRunOnIt()
        {
            using var h = new PipelineHarness();
            h.UpdateSettings(s => s.AuditOnly = false);
            var spam = h.Deliver(PipelineHarness.StoreA, "corpus/test/spam-01-m365-phish.eml");
            h.RunOnUi(() => h.Pipeline.Enqueue(spam));
            await h.WaitIdleAsync();

            var uiThread = h.UiThreadId;
            Assert.NotEmpty(h.Observer.ClassificationThreadIds);
            Assert.All(h.Observer.ClassificationThreadIds, id => Assert.NotEqual(uiThread, id));
            Assert.NotEmpty(h.Observer.ActionThreadIds);
            Assert.All(h.Observer.ActionThreadIds, id => Assert.Equal(uiThread, id));
            Assert.All(h.Mailbox.MoveThreadIds, id => Assert.Equal(uiThread, id));
        }

        [Fact]
        public async Task Req11_ClassificationProgressesWhileTheUiThreadIsBusy()
        {
            using var h = new PipelineHarness();
            var release = new ManualResetEventSlim(false);
            var uiBlocked = new ManualResetEventSlim(false);
            h.PostToUi(() => { uiBlocked.Set(); release.Wait(TimeSpan.FromSeconds(30)); });
            Assert.True(uiBlocked.Wait(TimeSpan.FromSeconds(10)));

            var files = new[] { "corpus/test/spam-01-m365-phish.eml", "corpus/test/ham-01-meeting-reply.eml", "corpus/test/spam-03-obfuscated.eml", "corpus/test/ham-03-newsletter-esp.eml" };
            foreach (var f in files)
            {
                h.Pipeline.Enqueue(h.Deliver(PipelineHarness.StoreA, f));
            }

            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (h.Observer.ClassificationThreadIds.Count < files.Length && DateTime.UtcNow < deadline)
            {
                await Task.Delay(20);
            }
            Assert.Equal(files.Length, h.Observer.ClassificationThreadIds.Count);
            release.Set();
            await h.WaitIdleAsync();
        }

        [Fact]
        public void Req11_EnqueueOnTheMailboxThreadReturnsPromptly()
        {
            using var h = new PipelineHarness();
            var snapshots = Enumerable.Range(0, 50)
                .Select(i => h.Deliver(PipelineHarness.StoreA, "corpus/test/spam-03-obfuscated.eml", uniqueSuffix: i.ToString()))
                .ToList();
            var elapsed = h.RunOnUi(() =>
            {
                var sw = Stopwatch.StartNew();
                foreach (var s in snapshots) h.Pipeline.Enqueue(s);
                return sw.Elapsed;
            });
            Assert.True(elapsed < TimeSpan.FromMilliseconds(250), $"enqueue of 50 messages took {elapsed.TotalMilliseconds} ms on the UI thread");
        }
    }
}
