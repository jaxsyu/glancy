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
