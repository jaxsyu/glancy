using System.IO;
using System.Text;
using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public class PersonalStateTests
{
    [Fact]
    public async Task RestartRequiresRepeatedFailureAndTheExactConfirmedData()
    {
        var directory = Directory.CreateTempSubdirectory("glancy-backup-");
        var path = Path.Combine(directory.FullName, "recent.bin");
        PersonalState<RecentList> Open() =>
            new("recent.bin", RecentList.Default, v => v.Valid(), folder: directory.FullName);
        try
        {
            var state = Open();
            var empty = new RecentList(false, []);
            File.WriteAllBytes(path, [1, 2, 3]);
            await state.Load();
            Assert.False(state.CanRestart);
            Assert.Null(state.RestartIfCurrent(null, empty));
            await state.Retry();
            Assert.True(state.CanRestart);
            var ticket = state.RecoveryTicket;
            byte[] replacement = [4, 5, 6];
            File.WriteAllBytes(path, replacement);
            await state.RestartIfCurrent(ticket, empty)!;
            Assert.NotEqual(DataFault.None, state.Fault);
            Assert.Equal(replacement, File.ReadAllBytes(path));
            Assert.Single(directory.GetFiles());
            await state.Retry();
            Assert.False(state.CanRestart);
            await state.Retry();
            Assert.Null(state.RestartIfCurrent(ticket, empty));
            var old = state.Generation;
            await state.RestartIfCurrent(state.RecoveryTicket, empty)!;
            Assert.Equal(DataFault.None, state.Fault);
            Assert.Equal(replacement, File.ReadAllBytes(Assert.Single(directory.GetFiles("*.bak")).FullName));
            var next = Open();
            await next.Load();
            Assert.Equal(DataFault.None, next.Fault);
            Assert.False(next.Value.Enabled);
            await state.Edit(v => v with { Enabled = true });
            await state.Record(old, v => v.Opened(@"C:\stale.pdf", 1));
            Assert.Empty(state.Value.Items);
            await state.Record(state.Generation, v => v.Opened(@"C:\new.md", 2));
            await next.Load();
            Assert.Equal(@"C:\new.md", Assert.Single(next.Value.Items).Path);
        }
        finally
        {
            foreach (var file in directory.GetFiles()) file.Delete();
            directory.Delete();
        }
    }

    [Fact]
    public async Task EmptyFileIsDamageAndConfirmedRecoveryCannotReplayAnEarlierToggle()
    {
        var directory = Directory.CreateTempSubdirectory("glancy-empty-history-");
        var path = Path.Combine(directory.FullName, "recent.bin");
        var state = new PersonalState<RecentList>("recent.bin", RecentList.Default,
            list => list.Valid(), folder: directory.FullName);
        try
        {
            File.WriteAllBytes(path, []);
            await state.Load();
            Assert.Equal(DataFault.Damaged, state.Fault);
            Assert.False(state.CanRestart);
            await state.Edit(v => v with { Enabled = true });
            await state.Retry();
            Assert.True(state.CanRestart);
            var ticket = state.RecoveryTicket;
            Assert.Null(state.RestartIfCurrent(ticket, RecentList.Default));
            await state.RestartIfCurrent(ticket, new(false, []))!;
            Assert.Equal(DataFault.None, state.Fault);
            Assert.Equal(0, Assert.Single(directory.GetFiles("*.bak")).Length);
            await state.Retry();
            Assert.False(state.Value.Enabled);
            Assert.Empty(state.Value.Items);
        }
        finally
        {
            foreach (var file in directory.GetFiles()) file.Delete();
            directory.Delete();
        }
    }

    [Fact]
    public async Task ConfirmedClearCannotEraseAnArrivalFromAnotherWindow()
    {
        var directory = Directory.CreateTempSubdirectory("glancy-confirm-");
        var state = new PersonalState<RecentList>("recent.bin", RecentList.Default,
            list => list.Valid(), folder: directory.FullName);
        try
        {
            await state.Load();
            await state.Record(state.Generation, list => list.Opened(@"C:\one.md", 1));
            var shown = state.Value;
            var generation = state.Generation;
            using var writing = new ManualResetEventSlim();
            using var resume = new ManualResetEventSlim();
            var update = state.Record(generation, list =>
            {
                writing.Set();
                if (!resume.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
                return list.Opened(@"C:\two.md", 2);
            });
            try
            {
                Assert.True(writing.Wait(TimeSpan.FromSeconds(5)));
                Assert.Null(state.EditIfCurrent(shown, generation, list => list.Clear()));
            }
            finally
            {
                resume.Set();
                await update;
            }
            Assert.Equal(generation, state.Generation);
            Assert.Null(state.EditIfCurrent(shown, generation, list => list.Clear()));
            Assert.Equal(2, state.Value.Items.Length);
            var latest = state.Value;
            await state.Edit(static list => list);
            Assert.Same(latest, state.Value);
            Assert.Null(state.EditIfCurrent(latest, generation, list => list.Clear()));
            var clear = state.EditIfCurrent(latest, state.Generation, list => list.Clear());
            Assert.NotNull(clear);
            await clear;
            Assert.Empty(state.Value.Items);
            Assert.True(state.Value.Enabled);
        }
        finally
        {
            File.Delete(Path.Combine(directory.FullName, "recent.bin"));
            directory.Delete();
        }
    }

    [Fact]
    public async Task SlowShellRemovalSurvivesADifferentLocalRemovalAndOtherInstallationsCannotRepublish()
    {
        const string a = @"C:\a.md", b = @"C:\b.pdf";
        var directory = Directory.CreateTempSubdirectory("glancy-jump-");
        PersonalState<RecentList> Open() =>
            new("recent.bin", RecentList.Default, list => list.Valid(), folder: directory.FullName);
        try
        {
            var store = Open();
            await store.Load();
            await store.Record(store.Generation, list => list.Opened(a, 1).Opened(b, 2));
            var sent = store.Value;
            var revision = store.Generation;
            var removed = new HashSet<string> { a };
            Assert.True(store.CurrentForPublication(sent));
            await store.Edit(list => list.Remove(b));
            await store.Reconcile(revision, (value, same) => value.Acknowledge(sent, removed, same));
            Assert.Empty(store.Value.Destinations());
            Assert.Equal(a, Assert.Single(store.Value.Items).Path);
            var other = Open();
            await other.Load();
            Assert.True(other.CurrentForPublication(other.Value));
            Assert.True(Assert.Single(other.Value.Items).HiddenOnTaskbar);
            await store.Edit(list => list.Clear());
            Assert.False(other.CurrentForPublication(other.Value));
            var cleared = store.Value;
            var version = store.Generation;
            await store.Edit(list => list.Clear());
            await store.Reconcile(version, (value, same) => value.Acknowledge(cleared, removed, same));
            Assert.True(store.Value.ClearTaskbar);
        }
        finally
        {
            File.Delete(Path.Combine(directory.FullName, "recent.bin"));
            directory.Delete();
        }
    }

    [Fact]
    public async Task ProtectedListsAreIndependentAndRejectStaleWorkAndDamagedData()
    {
        var directory = Directory.CreateTempSubdirectory("glancy-private-");
        var recentPath = Path.Combine(directory.FullName, "recent.bin");
        var positionPath = Path.Combine(directory.FullName, "place.bin");
        const string path = @"C:\secret-project\plan.md";
        PersonalState<RecentList> Recents() =>
            new("recent.bin", RecentList.Default, v => v.Valid(), folder: directory.FullName);
        PersonalState<PositionList> Places() =>
            new("place.bin", PositionList.Default, v => v.Valid(), v => !v.Enabled, directory.FullName);
        try
        {
            var recent = Recents();
            var places = Places();
            await Task.WhenAll(recent.Load(), places.Load());
            Assert.False(places.Value.Enabled);
            Assert.False(File.Exists(positionPath));
            await recent.Record(recent.Generation, list => list.Opened(path, 7));
            Assert.Equal(DataFault.None, recent.Fault);
            var bytes = File.ReadAllBytes(recentPath);
            Assert.Equal(-1, bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes("secret-project")));
            Assert.Equal(-1, bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes("secret-project")));
            var restarted = Recents();
            await restarted.Load();
            Assert.Equal(path, Assert.Single(restarted.Value.Items).Path);
            await places.Edit(_ => new PositionList(true, []));
            var place = new SavedPlace(SavedPlace.Key(path), 41, 0, 39.5, .8, Mode: PageMode.Page);
            await places.Record(places.Generation, list => list.Remember(place));
            var again = Places();
            await again.Load();
            Assert.Equal(place, again.Value.Find(path));
            var old = places.Generation;
            await places.Edit(_ => PositionList.Default);
            await places.Record(old, list => list.Remember(place));
            Assert.False(places.Value.Enabled);
            Assert.Empty(places.Value.Items);
            Assert.Equal(bytes, File.ReadAllBytes(recentPath));
            var epoch = recent.Generation;
            await recent.Edit(_ => RecentList.Default);
            await recent.Record(epoch, list => list.Opened(path, 8));
            Assert.Empty(recent.Value.Items);
            File.WriteAllBytes(recentPath, [1, 2, 3, 4]);
            await recent.Record(recent.Generation, list => list.Opened(path, 9));
            Assert.Equal(DataFault.Damaged, recent.Fault);
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, File.ReadAllBytes(recentPath));
            var damaged = Recents();
            await damaged.Load();
            Assert.NotEqual(DataFault.None, damaged.Fault);
            await damaged.Record(damaged.Generation, list => list.Opened(path, 9));
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, File.ReadAllBytes(recentPath));
            File.WriteAllBytes(recentPath, bytes);
            await damaged.Retry();
            Assert.Equal(DataFault.None, damaged.Fault);
            Assert.Equal(path, Assert.Single(damaged.Value.Items).Path);
        }
        finally
        {
            File.Delete(positionPath);
            File.Delete(recentPath);
            directory.Delete();
        }
    }

    [Fact]
    public async Task DisablingMemorySupersedesAFailedRecordBeforeRetry()
    {
        var folder = Directory.CreateTempSubdirectory("glancy-retry-");
        var file = Path.Combine(folder.FullName, "memory.bin");
        try
        {
            var state = new PersonalState<PositionList>("memory.bin", PositionList.Default,
                v => v.Valid(), v => !v.Enabled, folder.FullName);
            await state.Load();
            await state.Edit(_ => new PositionList(true, []));
            using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var place = new SavedPlace(SavedPlace.Key(@"C:\page.pdf"), 41, 0, 42, .5, Mode: PageMode.Width);
                await state.Record(state.Generation, v => v.Remember(place));
                Assert.NotEqual(DataFault.None, state.Fault);
                await state.Edit(_ => PositionList.Default);
            }
            await state.Retry();
            Assert.Equal(DataFault.None, state.Fault);
            Assert.False(state.Value.Enabled);
            Assert.Empty(state.Value.Items);
            Assert.Equal("Glancy:off:1"u8.ToArray(), File.ReadAllBytes(file));
        }
        finally
        {
            File.Delete(file);
            folder.Delete();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RetryPreservesEveryPendingExplicitEdit(bool clear)
    {
        var directory = Directory.CreateTempSubdirectory("glancy-edit-");
        var file = Path.Combine(directory.FullName, "recent.bin");
        try
        {
            PersonalState<RecentList> Create() => new("recent.bin", RecentList.Default,
                v => v.Valid(), folder: directory.FullName);
            var state = Create();
            await state.Load();
            await state.Record(state.Generation, list => list.Opened(@"C:\one.md", 1).Opened(@"C:\two.md", 2));
            using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                await state.Edit(list => clear ? list with { Items = [] } : list.Remove(@"C:\two.md"));
                Assert.NotEqual(DataFault.None, state.Fault);
                await state.Edit(list => clear ? list with { Enabled = false } : list.Remove(@"C:\one.md"));
                Assert.Equal(2, state.Value.Items.Length);
                Assert.True(state.Value.Enabled);
            }
            await state.Retry();
            Assert.Equal(DataFault.None, state.Fault);
            var reopened = Create();
            await reopened.Load();
            Assert.Equal(DataFault.None, reopened.Fault);
            Assert.False(state.Busy);
            Assert.False(reopened.Busy);
            Assert.Equal(!clear, reopened.Value.Enabled);
            Assert.Empty(reopened.Value.Items);
        }
        finally
        {
            File.Delete(file);
            directory.Delete();
        }
    }

    [Fact]
    public async Task DeniedReplacementRetainsTheLastDurableStateUntilRetry()
    {
        var directory = Directory.CreateTempSubdirectory("glancy-denied-");
        var file = Path.Combine(directory.FullName, "list.bin");
        try
        {
            var state = new PersonalState<RecentList>("list.bin", RecentList.Default,
                v => v.Valid(), folder: directory.FullName);
            await state.Load();
            await state.Record(state.Generation, list => list.Opened(@"C:\one.md", 1));
            var saved = File.ReadAllBytes(file);
            using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                await state.Edit(_ => RecentList.Default);
                Assert.NotEqual(DataFault.None, state.Fault);
                Assert.Single(state.Value.Items);
                Assert.Equal(StoreAction.Save, state.Action);
                Assert.False(state.CanRestart);
                Assert.Equal(saved, File.ReadAllBytes(file));
                Assert.Single(directory.GetFiles());
            }
            await state.Retry();
            Assert.Equal(DataFault.None, state.Fault);
            Assert.Empty(state.Value.Items);
        }
        finally
        {
            File.Delete(file);
            directory.Delete();
        }
    }
}
