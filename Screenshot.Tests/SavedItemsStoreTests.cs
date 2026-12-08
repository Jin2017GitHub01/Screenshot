using System.IO;
using Xunit;

namespace Screenshot.Tests;

public sealed class SavedItemsStoreTests
{
    [Fact]
    public void AddRemoveClearAndReload_PersistsItemsNewestFirst()
    {
        string tempJson = Path.Combine(Path.GetTempPath(), $"CaptureEverything_SavedTest_{Guid.NewGuid():N}.json");
        try
        {
            var store = new SavedItemsStore(tempJson);
            Assert.Empty(store.Items);

            store.Add(@"C:\Temp\shot1.png", SavedItemKind.Screenshot, "1280 × 720 px");
            store.Add(@"C:\Temp\clip1.mp4", SavedItemKind.Video, "1920 × 1080 px • 0:12");
            store.Add(@"C:\Temp\rec1.mp3", SavedItemKind.Audio, "0:45");

            Assert.Equal(3, store.Items.Count);
            Assert.Equal("rec1.mp3", store.Items[0].FileName);
            Assert.Equal(SavedItemKind.Audio, store.Items[0].Kind);
            Assert.Equal("clip1.mp4", store.Items[1].FileName);
            Assert.Equal("shot1.png", store.Items[2].FileName);

            // Re-adding an existing path moves it to the top without duplicating.
            store.Add(@"C:\Temp\shot1.png", SavedItemKind.Screenshot, "800 × 600 px");
            Assert.Equal(3, store.Items.Count);
            Assert.Equal("shot1.png", store.Items[0].FileName);
            Assert.Equal("800 × 600 px", store.Items[0].Detail);

            // Reload from disk verifies persistence.
            var reloaded = new SavedItemsStore(tempJson);
            Assert.Equal(3, reloaded.Items.Count);
            Assert.Equal("shot1.png", reloaded.Items[0].FileName);

            // Remove single entry.
            Assert.True(reloaded.Remove(reloaded.Items[1].FilePath));
            Assert.Equal(2, reloaded.Items.Count);

            // Clear removes all entries and persists.
            reloaded.Clear();
            Assert.Empty(reloaded.Items);
            Assert.Empty(new SavedItemsStore(tempJson).Items);
        }
        finally
        {
            AudioRecorder.DeleteFileBestEffort(tempJson);
        }
    }

    [Fact]
    public void Add_CapsHistoryAt50Entries()
    {
        string tempJson = Path.Combine(Path.GetTempPath(), $"CaptureEverything_CapTest_{Guid.NewGuid():N}.json");
        try
        {
            var store = new SavedItemsStore(tempJson);
            for (int i = 0; i < 60; i++)
                store.Add($@"C:\Temp\shot_{i:D2}.png", SavedItemKind.Screenshot);

            Assert.Equal(50, store.Items.Count);
            Assert.Equal("shot_59.png", store.Items[0].FileName);
            Assert.Equal("shot_10.png", store.Items[49].FileName);
        }
        finally
        {
            AudioRecorder.DeleteFileBestEffort(tempJson);
        }
    }
}
