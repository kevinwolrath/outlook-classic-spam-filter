using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using SpamFilter.Core;
using SpamFilter.Core.Classification;
using SpamFilter.Core.Model;
using SpamFilter.Core.Training;
using SpamFilter.Storage;
using SpamFilter.Tests.TestSupport;
using Xunit;

namespace SpamFilter.Tests.Acceptance
{
    /// <summary>REQ-10: no external network requests. REQ-20: never executes attachments, follows links or downloads remote content.</summary>
    public class Req10_20_IsolationTests
    {
        private static readonly string[] ForbiddenNamespacePrefixes =
        {
            "System.Net", "System.Diagnostics.Process", "System.Diagnostics.ProcessStartInfo", "System.Web", "System.ServiceModel", "System.Management"
        };

        private static readonly string[] ForbiddenNativeModules = { "wininet", "winhttp", "urlmon", "ws2_32", "wsock32", "shell32", "dnsapi" };

        private static IEnumerable<string> ReferencedTypeNames(MetadataReader reader)
        {
            foreach (var handle in reader.TypeReferences)
            {
                var type = reader.GetTypeReference(handle);
                yield return reader.GetString(type.Namespace) + "." + reader.GetString(type.Name);
            }
        }

        public static TheoryData<string> EngineAssemblies => new TheoryData<string>
        {
            typeof(SpamClassifier).Assembly.Location,
            typeof(SpamFilterDatabase).Assembly.Location,
        };

        [Theory]
        [MemberData(nameof(EngineAssemblies))]
        public void Req10_20_EngineAssembliesReferenceNoNetworkProcessOrShellApis(string assemblyPath)
        {
            using var stream = File.OpenRead(assemblyPath);
            using var pe = new PEReader(stream);
            var reader = pe.GetMetadataReader();

            var offending = ReferencedTypeNames(reader)
                .Where(name => ForbiddenNamespacePrefixes.Any(prefix => name == prefix || name.StartsWith(prefix + ".", StringComparison.Ordinal)))
                .ToList();
            Assert.Empty(offending);

            var modules = reader.ModuleReferences.Select(h => reader.GetString(reader.GetModuleReference(h).Name).ToLowerInvariant()).ToList();
            foreach (var module in modules)
            {
                Assert.DoesNotContain(ForbiddenNativeModules, forbidden => module.StartsWith(forbidden, StringComparison.Ordinal));
            }

            var members = reader.MemberReferences.Select(h =>
            {
                var member = reader.GetMemberReference(h);
                var parent = member.Parent.Kind == HandleKind.TypeReference
                    ? reader.GetString(reader.GetTypeReference((TypeReferenceHandle)member.Parent).Name)
                    : string.Empty;
                return parent + "::" + reader.GetString(member.Name);
            }).ToList();
            foreach (var forbidden in new[] { "Assembly::Load", "Assembly::LoadFrom", "Assembly::LoadFile", "Assembly::UnsafeLoadFrom", "Activator::CreateInstance", "Type::GetTypeFromProgID", "Type::GetTypeFromCLSID" })
            {
                Assert.DoesNotContain(forbidden, members);
            }
        }

        [Fact]
        public void Req20_AttachmentModelCarriesNoExecutableContent()
        {
            var forbidden = new[] { typeof(byte[]), typeof(Stream), typeof(ReadOnlyMemory<byte>), typeof(Memory<byte>) };
            foreach (var type in new[] { typeof(AttachmentInfo), typeof(EmailMessage) })
            {
                foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
                {
                    Assert.DoesNotContain(property.PropertyType, forbidden);
                }
                foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
                {
                    Assert.DoesNotContain(field.FieldType, forbidden);
                }
            }
        }

        [Fact]
        public void Req20_DangerousAttachmentsAndRemoteContentAreAnalysedByNameOnly()
        {
            var message = Fixtures.Load("messages/remote-content-attachments.eml");
            Assert.Equal(new[] { "setup.exe", "script.js", "page.html" }, message.Attachments.Select(a => a.FileName));
            Assert.All(message.Attachments, a => Assert.True(a.Size > 0));

            var result = new SpamClassifier(new InMemoryTrainingStore(), FilterSettings.CreateDefault()).Classify(message, SenderLists.Empty);
            Assert.Contains("ATTACHMENT_EXECUTABLE", result.Reasons.Select(r => r.Code));
            Assert.Contains("URL_IP_HOST", result.Reasons.Select(r => r.Code));
        }

#if NET
        private sealed class NetworkEventListener : System.Diagnostics.Tracing.EventListener
        {
            public readonly List<string> Events = new List<string>();
            protected override void OnEventSourceCreated(System.Diagnostics.Tracing.EventSource source)
            {
                if (source.Name.StartsWith("System.Net", StringComparison.Ordinal) || source.Name.StartsWith("Private.InternalDiagnostics.System.Net", StringComparison.Ordinal))
                {
                    EnableEvents(source, System.Diagnostics.Tracing.EventLevel.Verbose, System.Diagnostics.Tracing.EventKeywords.All);
                }
            }
            protected override void OnEventWritten(System.Diagnostics.Tracing.EventWrittenEventArgs e)
            {
                lock (Events) Events.Add(e.EventSource.Name + ":" + e.EventName);
            }
        }

        [Fact]
        public void Req10_20_ClassifyingUrlHeavyContentRaisesNoNetworkActivity()
        {
            using var listener = new NetworkEventListener();
            var store = new InMemoryTrainingStore();
            var trainer = new Trainer(store);
            var classifier = new SpamClassifier(store, FilterSettings.CreateDefault());
            var files = Directory.GetFiles(RepoPaths.Fixture("corpus"), "*.eml", SearchOption.AllDirectories)
                .Concat(Directory.GetFiles(RepoPaths.Fixture("messages"), "*.eml"));
            foreach (var file in files)
            {
                var message = Fixtures.LoadAbsolute(file);
                classifier.Classify(message, SenderLists.Empty);
                trainer.Train(message, MessageKey.Compute(message, "net"), TrainingLabel.Spam);
            }
            lock (listener.Events) Assert.Empty(listener.Events);
        }
#endif
    }
}
