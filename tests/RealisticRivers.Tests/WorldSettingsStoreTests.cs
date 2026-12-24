using System.Collections.Generic;
using System.Text;
using RealisticRivers.Planner;
using Xunit;

namespace RealisticRivers.Tests
{
    public class WorldSettingsStoreTests
    {
        private readonly Dictionary<string, byte[]> save = new Dictionary<string, byte[]>();

        private WorldSettingsStore Store => new WorldSettingsStore(key => save.TryGetValue(key, out byte[] data) ? data : null, (key, data) => save[key] = data);

        private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

        [Fact]
        public void ANewSaveHasNone()
        {
            Assert.Null(Store.Load(out WorldSettingsStore.State state, out _));
            Assert.Equal(WorldSettingsStore.State.None, state);
        }

        [Fact]
        public void LockedSettingsComeBack()
        {
            Store.Lock(new WorldRiverSettings { OwnTerrain = true, WidthScale = 2 });
            WorldRiverSettings loaded = Store.Load(out WorldSettingsStore.State state, out bool fromBackup);
            Assert.Equal(WorldSettingsStore.State.Readable, state);
            Assert.False(fromBackup);
            Assert.True(loaded.OwnTerrain);
            Assert.Equal(2, loaded.WidthScale);
        }

        [Fact]
        public void SettingsOfANewerVersionAreRecognised()
        {
            int newer = WorldRiverSettings.CurrentVersion + 1;
            save[WorldRiverSettings.SaveKey] = Bytes($"{{\"Version\":{newer},\"SomethingNew\":true}}");
            WorldRiverSettings loaded = Store.Load(out WorldSettingsStore.State state, out _);
            Assert.Equal(WorldSettingsStore.State.Newer, state);
            Assert.Equal(newer, loaded.Version);
        }

        [Theory]
        [InlineData("{\"Version\":57,\"OwnTer")]
        [InlineData("{}")]
        [InlineData("null")]
        [InlineData("")]
        public void DamagedSettingsAreReadFromTheSecondCopyAndPutBack(string damaged)
        {
            Store.Lock(new WorldRiverSettings { OwnTerrain = true });
            byte[] good = save[WorldRiverSettings.SaveKey];
            save[WorldRiverSettings.SaveKey] = Bytes(damaged);
            Assert.True(Store.Load(out WorldSettingsStore.State state, out bool fromBackup).OwnTerrain);
            Assert.Equal(WorldSettingsStore.State.Readable, state);
            Assert.True(fromBackup);
            Store.Repair();
            Assert.Equal(good, save[WorldRiverSettings.SaveKey]);
        }

        [Fact]
        public void DamagedSettingsWithoutASecondCopyAreNotMistakenForANewWorld()
        {
            byte[] damaged = Bytes("{\"Version\":");
            save[WorldRiverSettings.SaveKey] = damaged;
            Assert.Null(Store.Load(out WorldSettingsStore.State state, out _));
            Assert.Equal(WorldSettingsStore.State.Unreadable, state);
            Store.Repair();
            Assert.Equal(damaged, save[WorldRiverSettings.SaveKey]);
            Store.Lock(new WorldRiverSettings());
            Assert.Equal(damaged, save[WorldSettingsStore.UnreadableKey]);
        }

        [Fact]
        public void WorldsLockedBeforeTheSecondCopyExistedGetOneKeepingTheirVersion()
        {
            byte[] old = Bytes("{\"Version\":12,\"WidthScale\":1.5}");
            save[WorldRiverSettings.SaveKey] = old;
            Store.Repair();
            Assert.Equal(old, save[WorldSettingsStore.BackupKey]);
            Assert.Equal(12, Store.Load(out _, out _).Version);
        }
    }
}
