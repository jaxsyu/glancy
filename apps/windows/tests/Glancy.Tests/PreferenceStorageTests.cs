using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using Glancy.View;
using Xunit;

namespace Glancy.Tests;

public sealed class PreferenceStorageTests
{
    [Theory]
    [InlineData("{}")]
    [InlineData("{\"Version\":2,\"RemoteImages\":true}")]
    [InlineData("{\"Version\":1,\"RemoteImages\":false,\"RemoteImages\":true}")]
    public void UnreadablePreferencesNeverOptInOrOverwriteTheOriginal(string damaged)
    {
        WithPreferences((folder, path) =>
        {
            File.WriteAllText(path, damaged);
            var preferences = new Preferences(folder);
            Assert.True(preferences.Unavailable);
            Assert.False(preferences.CanRetry);
            Assert.False(preferences.Current.RemoteImages);
            preferences.Set(preferences.Current with { Width = 580 });
            preferences.Retry();
            preferences.Flush();
            Assert.Equal(damaged, File.ReadAllText(path));
        });
    }

    [Fact]
    public async Task RetryingUnreadablePreferencesRequiresAValidSavedChoice()
    {
        var directory = Directory.CreateTempSubdirectory("glancy-reload-");
        var path = Path.Combine(directory.FullName, "preferences.json");
        try
        {
            File.WriteAllText(path, "{}");
            var preferences = new Preferences(directory.FullName);
            Assert.True(preferences.NeedsReload);
            File.Delete(path);
            Assert.Null(await preferences.Reload());
            Assert.False(preferences.Current.RemoteImages);
            var saved = new Options { RemoteImages = false, Width = 640 };
            File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(saved));
            Assert.Equal(saved, await preferences.Reload());
            Assert.False(preferences.Unavailable);
            preferences.Set(saved);
            preferences.Flush();
            Assert.Equal(saved, new Preferences(directory.FullName).Current);
        }
        finally
        {
            File.Delete(path);
            directory.Delete();
        }
    }

    [Fact]
    public void PreviewDistinguishesFirstUseFromMissingOrUnavailableSavedConsent()
    {
        WithPreferences((folder, path) =>
        {
            var preview = new Preferences.PreviewReader(folder);
            Assert.True(preview.Read());
            File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(new Options { RemoteImages = false }));
            Assert.False(preview.Read());
            using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Assert.Null(new Preferences.PreviewReader(folder).Read());
            File.Delete(path);
            Assert.Null(preview.Read());
            var damaged = new Preferences.PreviewReader(folder);
            File.WriteAllText(path, "{}");
            Assert.Null(damaged.Read());
            File.Delete(path);
            Assert.Null(damaged.Read());
            File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(new Options()));
            Assert.True(damaged.Read());
            Assert.True(preview.Read());
        });
    }

    [Fact]
    public void ReadingOnAWorkerDoesNotBindDebouncedSavesToIt()
    {
        WithPreferences((folder, path) =>
        {
            var original = new Options { RemoteImages = false, Language = LanguageChoice.English };
            File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(original));
            Preferences? preferences = null;
            StaTest.RunSta(() =>
            {
                preferences = new Preferences(folder);
                Assert.Null(Dispatcher.FromThread(Thread.CurrentThread));
            });
            Assert.NotNull(preferences);
            Assert.Equal(original, preferences.Current);
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                AwaitNotification(preferences, () => preferences.Set(original with { Width = 641 }));
                Assert.True(preferences.CanRetry);
            }
            AwaitNotification(preferences, preferences.Retry);
            Assert.Equal(original with { Width = 641 }, new Preferences(folder).Current);
        });
    }

    [Fact]
    public void AFailedImageChoiceCanBeRetriedAndReopened()
    {
        WithPreferences((folder, path) =>
        {
            var original = new Options { Theme = AppearanceChoice.Warm };
            File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(original));
            var preferences = new Preferences(folder);
            Assert.Equal(original, preferences.Current);
            var changed = original with { RemoteImages = false };
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                AwaitNotification(preferences, () => preferences.Set(changed));
                Assert.True(preferences.CanRetry);
                Assert.Equal(changed, preferences.Current);
                Assert.Equal(original, Options.FromStorage(File.ReadAllBytes(path)));
            }
            AwaitNotification(preferences, preferences.Retry);
            Assert.False(preferences.CanRetry);
            Assert.False(preferences.Unavailable);
            Assert.Equal(changed, new Preferences(folder).Current);
            Assert.Single(Directory.GetFiles(folder));
        });
    }

    [Fact]
    public void ImmediateExitWritesTheLatestChoiceEvenIfTheFirstWriteIsInFlight()
    {
        WithPreferences((folder, _) =>
        {
            var preferences = new Preferences(folder);
            var original = preferences.Current;
            Assert.True(original.RemoteImages);
            preferences.Set(original with { RemoteImages = false });
            preferences.Set(original);
            preferences.Flush();
            Assert.Equal(original, new Preferences(folder).Current);
            var revised = original with { RemoteImages = false, Size = 19 };
            preferences.Set(revised);
            preferences.Flush();
            Assert.Equal(revised, new Preferences(folder).Current);
            Assert.Single(Directory.GetFiles(folder));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnotherReadersOptOutSurvivesStaleLayoutChanges(bool retry)
    {
        WithPreferences((folder, path) =>
        {
            var original = new Options { Width = 650 };
            File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(original));
            var first = new Preferences(folder);
            var second = new Preferences(folder);
            var changed = first.Current with { Width = 700 };
            if (retry)
            {
                using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                    AwaitNotification(first, () => first.Set(changed));
                Assert.True(first.CanRetry);
            }
            else first.Set(changed);
            second.Set(second.Current with { RemoteImages = false, Language = LanguageChoice.Chinese });
            second.Flush();
            Assert.False(new Preferences(folder).Current.RemoteImages);
            if (retry) AwaitNotification(first, first.Retry);
            first.Flush();
            Assert.False(first.Unavailable);
            Assert.Equal(second.Current with { Width = 700 }, new Preferences(folder).Current);
            first.Set(first.Current with { Size = 18 });
            first.Flush();
            Assert.Equal(second.Current with { Width = 700, Size = 18 }, new Preferences(folder).Current);
            Assert.Single(Directory.GetFiles(folder));
        });
    }

    [Fact]
    public void LayoutSaveAfterAnExternalInvalidChangePreservesTheFile()
    {
        WithPreferences((folder, path) =>
        {
            var open = new Preferences(folder);
            File.WriteAllText(path, "{}");
            open.Set(open.Current with { Size = 18 });
            open.Flush();
            Assert.True(open.CanRetry);
            Assert.Equal("{}", File.ReadAllText(path));
        });
    }

    private static void AwaitNotification(Preferences preferences, Action action)
    {
        var frame = new DispatcherFrame();
        var watchdog = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        var notified = false;
        void Changed() { notified = true; frame.Continue = false; }
        watchdog.Tick += (_, _) => frame.Continue = false;
        preferences.StorageChanged += Changed;
        try
        {
            watchdog.Start();
            action();
            Dispatcher.PushFrame(frame);
            Assert.True(notified);
        }
        finally
        {
            watchdog.Stop();
            preferences.StorageChanged -= Changed;
        }
    }

    private static void WithPreferences(Action<string, string> test) => StaTest.RunSta(() =>
    {
        var folder = Directory.CreateTempSubdirectory("glancy-preferences-");
        var path = Path.Combine(folder.FullName, "preferences.json");
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        try { test(folder.FullName, path); }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
            File.Delete(path);
            folder.Delete();
        }
    });
}
