using System;
using System.IO;
using System.Text;
using SpamFilter.Core.Mime;
using SpamFilter.Core.Model;
using SpamFilter.Core.Training;
using SpamFilter.Storage;

namespace SpamFilter.Tests.TestSupport
{
    public static class RepoPaths
    {
        private static readonly Lazy<string> RootPath = new Lazy<string>(() =>
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "SpamFilter.sln"))) dir = dir.Parent;
            if (dir == null) throw new InvalidOperationException("Repository root (SpamFilter.sln) not found above " + AppContext.BaseDirectory);
            return dir.FullName;
        });

        public static string Root => RootPath.Value;

        public static string Combine(params string[] parts) => Path.Combine(Root, Path.Combine(parts));

        public static string Fixture(string relative) => Path.Combine(Root, "tests", "Fixtures", relative.Replace('/', Path.DirectorySeparatorChar));
    }

    public static class Fixtures
    {
        public static string Raw(string relative) => File.ReadAllText(RepoPaths.Fixture(relative), Encoding.UTF8);

        public static EmailMessage Load(string relative) => MimeMessageParser.Parse(Raw(relative));

        public static EmailMessage LoadAbsolute(string path) => MimeMessageParser.Parse(File.ReadAllText(path, Encoding.UTF8));
    }

    public sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "spamfilter-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public string File(string name) => System.IO.Path.Combine(Path, name);

        public void Dispose()
        {
            try
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                Directory.Delete(Path, true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>Creates either training store implementation for theory tests.</summary>
    public sealed class TrainingStores : IDisposable
    {
        private readonly TempDirectory _dir;
        private readonly SpamFilterDatabase _db;

        private TrainingStores(ITrainingStore store, TempDirectory dir, SpamFilterDatabase db)
        {
            Store = store;
            _dir = dir;
            _db = db;
        }

        public ITrainingStore Store { get; }

        public static TrainingStores Create(string kind)
        {
            if (kind == "memory") return new TrainingStores(new InMemoryTrainingStore(), null, null);
            var dir = new TempDirectory();
            var db = SpamFilterDatabase.Open(dir.File("training.db"));
            return new TrainingStores(new SqliteTrainingStore(db), dir, db);
        }

        public void Dispose()
        {
            _db?.Dispose();
            _dir?.Dispose();
        }
    }
}
