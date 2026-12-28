using NUnit.Framework;
using BugsnagUnity;
using System;
using System.IO;
using UnityEngine;

namespace BugsnagUnityTests
{
    // Moves any existing Bugsnag cache under Application.persistentDataPath aside, and restores it on Dispose,
    // so tests can use the real cache directory without touching a developer's data.
    internal sealed class TemporaryBugsnagCacheDirectory : IDisposable
    {
        public readonly string CacheDirectory = Application.persistentDataPath + "/Bugsnag";
        private readonly string _backupDirectory;

        public TemporaryBugsnagCacheDirectory()
        {
            if (Directory.Exists(CacheDirectory))
            {
                _backupDirectory = CacheDirectory + "_unittest_backup_" + Guid.NewGuid().ToString("N");
                Directory.Move(CacheDirectory, _backupDirectory);
            }
        }

        public void Dispose()
        {
            if (Directory.Exists(CacheDirectory))
            {
                Directory.Delete(CacheDirectory, true);
            }
            if (_backupDirectory != null && Directory.Exists(_backupDirectory))
            {
                Directory.Move(_backupDirectory, CacheDirectory);
            }
        }
    }

    // Exercises CacheManager against the real file system under Application.persistentDataPath.
    [TestFixture]
    public class CacheManagerTests
    {
        private TemporaryBugsnagCacheDirectory _cacheScope;
        private string _cacheDirectory;

        private string EventsDirectory => _cacheDirectory + "/Events";
        private string SessionsDirectory => _cacheDirectory + "/Sessions";
        private string DeviceIdFile => _cacheDirectory + "/deviceId.txt";

        [SetUp]
        public void SetUp()
        {
            _cacheScope = new TemporaryBugsnagCacheDirectory();
            _cacheDirectory = _cacheScope.CacheDirectory;
        }

        [TearDown]
        public void TearDown()
        {
            _cacheScope.Dispose();
        }

        private static CacheManager MakeCacheManager(int maxEvents = 32, int maxSessions = 128, bool generateAnonymousId = true)
        {
            var config = new Configuration(TestConstants.ApiKey)
            {
                MaxPersistedEvents = maxEvents,
                MaxPersistedSessions = maxSessions,
                GenerateAnonymousId = generateAnonymousId,
            };
            return new CacheManager(config);
        }

        private string EventPath(string id) => EventsDirectory + "/" + id + ".event";
        private string SessionPath(string id) => SessionsDirectory + "/" + id + ".session";

        // CacheManager orders files by creation time. Unix has no API to set it directly, but moving the
        // modification time back also moves the reported creation time back on macOS and Linux.
        private static void SetFileTime(string path, DateTime utcTime)
        {
            try
            {
                File.SetCreationTimeUtc(path, utcTime);
            }
            catch
            {
                // not supported on every platform; the write time below covers it
            }
            File.SetLastWriteTimeUtc(path, utcTime);

            // Don't let tests run with the wrong timestamps on a platform where creation time can't be moved.
            var actual = File.GetCreationTimeUtc(path);
            if (Math.Abs((actual - utcTime).TotalSeconds) > 2)
            {
                Assert.Ignore("Cannot set file creation time on this platform (wanted " + utcTime.ToString("o") + ", got " + actual.ToString("o") + ")");
            }
        }

        // ---- Construction ----

        [Test]
        public void Constructor_CreatesCacheDirectories()
        {
            MakeCacheManager();

            Assert.IsTrue(Directory.Exists(_cacheDirectory));
            Assert.IsTrue(Directory.Exists(EventsDirectory));
            Assert.IsTrue(Directory.Exists(SessionsDirectory));
        }

        // ---- Events ----

        [Test]
        public void SaveEventToCache_WritesFileThatCanBeReadBack()
        {
            var cache = MakeCacheManager();
            var id = Guid.NewGuid().ToString();
            const string json = "{\"event\":\"data\"}";

            cache.SaveEventToCache(id, json);

            Assert.IsTrue(File.Exists(EventPath(id)));
            Assert.AreEqual(json, cache.GetCachedEvent(id));
            CollectionAssert.AreEqual(new[] { id }, cache.GetCachedEventIds());
        }

        [Test]
        public void GetCachedEvent_UnknownId_ReturnsNull()
        {
            var cache = MakeCacheManager();

            Assert.IsNull(cache.GetCachedEvent(Guid.NewGuid().ToString()));
        }

        [Test]
        public void RemoveCachedEvent_DeletesOnlyThatEvent()
        {
            var cache = MakeCacheManager();
            var keep = Guid.NewGuid().ToString();
            var remove = Guid.NewGuid().ToString();
            cache.SaveEventToCache(keep, "{}");
            cache.SaveEventToCache(remove, "{}");

            cache.RemoveCachedEvent(remove);

            Assert.IsFalse(File.Exists(EventPath(remove)));
            Assert.IsNull(cache.GetCachedEvent(remove));
            CollectionAssert.AreEqual(new[] { keep }, cache.GetCachedEventIds());
        }

        [Test]
        public void RemoveCachedEvent_UnknownId_DoesNothing()
        {
            var cache = MakeCacheManager();
            var id = Guid.NewGuid().ToString();
            cache.SaveEventToCache(id, "{}");

            Assert.DoesNotThrow(() => cache.RemoveCachedEvent(Guid.NewGuid().ToString()));
            CollectionAssert.AreEqual(new[] { id }, cache.GetCachedEventIds());
        }

        [Test]
        public void SaveEventToCache_OverMaxPersistedEvents_RemovesOldestFirst()
        {
            var cache = MakeCacheManager(maxEvents: 2);
            var oldest = Guid.NewGuid().ToString();
            var middle = Guid.NewGuid().ToString();
            var newest = Guid.NewGuid().ToString();

            cache.SaveEventToCache(oldest, "{}");
            SetFileTime(EventPath(oldest), DateTime.UtcNow.AddHours(-3));
            cache.SaveEventToCache(middle, "{}");
            SetFileTime(EventPath(middle), DateTime.UtcNow.AddHours(-2));
            cache.SaveEventToCache(newest, "{}");

            Assert.IsFalse(File.Exists(EventPath(oldest)));
            CollectionAssert.AreEqual(new[] { middle, newest }, cache.GetCachedEventIds());
        }

        [Test]
        public void GetCachedEventIds_ReturnsIdsInCreationOrder()
        {
            var cache = MakeCacheManager();
            // Names are deliberately not in creation order, so a name sort would give a different result.
            cache.SaveEventToCache("c", "{}");
            cache.SaveEventToCache("a", "{}");
            cache.SaveEventToCache("b", "{}");
            SetFileTime(EventPath("b"), DateTime.UtcNow.AddHours(-3));
            SetFileTime(EventPath("c"), DateTime.UtcNow.AddHours(-2));
            SetFileTime(EventPath("a"), DateTime.UtcNow.AddHours(-1));

            CollectionAssert.AreEqual(new[] { "b", "c", "a" }, cache.GetCachedEventIds());
        }

        [Test]
        public void GetCachedEventIds_IgnoresFilesWithOtherExtensions()
        {
            var cache = MakeCacheManager();
            File.WriteAllText(EventsDirectory + "/not-an-event.txt", "{}");
            var id = Guid.NewGuid().ToString();
            cache.SaveEventToCache(id, "{}");

            CollectionAssert.AreEqual(new[] { id }, cache.GetCachedEventIds());
        }

        // ---- Sessions ----

        [Test]
        public void SaveSessionToCache_WritesFileThatCanBeReadBack()
        {
            var cache = MakeCacheManager();
            var id = Guid.NewGuid().ToString();
            const string json = "{\"session\":\"data\"}";

            cache.SaveSessionToCache(id, json);

            Assert.IsTrue(File.Exists(SessionPath(id)));
            Assert.AreEqual(json, cache.GetCachedSession(id));
            CollectionAssert.AreEqual(new[] { id }, cache.GetCachedSessionIds());
        }

        [Test]
        public void GetCachedSession_UnknownId_ReturnsNull()
        {
            var cache = MakeCacheManager();

            Assert.IsNull(cache.GetCachedSession(Guid.NewGuid().ToString()));
        }

        [Test]
        public void RemoveCachedSession_DeletesOnlyThatSession()
        {
            var cache = MakeCacheManager();
            var keep = Guid.NewGuid().ToString();
            var remove = Guid.NewGuid().ToString();
            cache.SaveSessionToCache(keep, "{}");
            cache.SaveSessionToCache(remove, "{}");

            cache.RemoveCachedSession(remove);

            Assert.IsFalse(File.Exists(SessionPath(remove)));
            Assert.IsNull(cache.GetCachedSession(remove));
            CollectionAssert.AreEqual(new[] { keep }, cache.GetCachedSessionIds());
        }

        [Test]
        public void SaveSessionToCache_OverMaxPersistedSessions_RemovesOldestFirst()
        {
            var cache = MakeCacheManager(maxSessions: 2);
            var oldest = Guid.NewGuid().ToString();
            var middle = Guid.NewGuid().ToString();
            var newest = Guid.NewGuid().ToString();

            cache.SaveSessionToCache(oldest, "{}");
            SetFileTime(SessionPath(oldest), DateTime.UtcNow.AddHours(-3));
            cache.SaveSessionToCache(middle, "{}");
            SetFileTime(SessionPath(middle), DateTime.UtcNow.AddHours(-2));
            cache.SaveSessionToCache(newest, "{}");

            Assert.IsFalse(File.Exists(SessionPath(oldest)));
            CollectionAssert.AreEqual(new[] { middle, newest }, cache.GetCachedSessionIds());
        }

        [Test]
        public void GetCachedSessionIds_ReturnsIdsInCreationOrder()
        {
            var cache = MakeCacheManager();
            cache.SaveSessionToCache("c", "{}");
            cache.SaveSessionToCache("a", "{}");
            cache.SaveSessionToCache("b", "{}");
            SetFileTime(SessionPath("b"), DateTime.UtcNow.AddHours(-3));
            SetFileTime(SessionPath("c"), DateTime.UtcNow.AddHours(-2));
            SetFileTime(SessionPath("a"), DateTime.UtcNow.AddHours(-1));

            CollectionAssert.AreEqual(new[] { "b", "c", "a" }, cache.GetCachedSessionIds());
        }

        [Test]
        public void EventsAndSessions_AreStoredSeparately()
        {
            var cache = MakeCacheManager();
            var eventId = Guid.NewGuid().ToString();
            var sessionId = Guid.NewGuid().ToString();

            cache.SaveEventToCache(eventId, "{\"e\":1}");
            cache.SaveSessionToCache(sessionId, "{\"s\":1}");

            CollectionAssert.AreEqual(new[] { eventId }, cache.GetCachedEventIds());
            CollectionAssert.AreEqual(new[] { sessionId }, cache.GetCachedSessionIds());
            Assert.IsNull(cache.GetCachedEvent(sessionId));
            Assert.IsNull(cache.GetCachedSession(eventId));
        }

        // ---- Expiry ----

        [Test]
        public void Constructor_RemovesPayloadsOlderThan60Days()
        {
            var first = MakeCacheManager();
            var expiredEvent = Guid.NewGuid().ToString();
            var freshEvent = Guid.NewGuid().ToString();
            var expiredSession = Guid.NewGuid().ToString();
            var freshSession = Guid.NewGuid().ToString();
            first.SaveEventToCache(expiredEvent, "{}");
            first.SaveEventToCache(freshEvent, "{}");
            first.SaveSessionToCache(expiredSession, "{}");
            first.SaveSessionToCache(freshSession, "{}");
            SetFileTime(EventPath(expiredEvent), DateTime.UtcNow.AddDays(-61));
            SetFileTime(SessionPath(expiredSession), DateTime.UtcNow.AddDays(-61));
            SetFileTime(EventPath(freshEvent), DateTime.UtcNow.AddDays(-59));

            var second = MakeCacheManager();

            CollectionAssert.AreEqual(new[] { freshEvent }, second.GetCachedEventIds());
            CollectionAssert.AreEqual(new[] { freshSession }, second.GetCachedSessionIds());
        }

        // ---- Device ID ----

        [Test]
        public void GetCachedDeviceId_AnonymousIdDisabled_ReturnsEmptyAndWritesNothing()
        {
            var cache = MakeCacheManager(generateAnonymousId: false);

            Assert.AreEqual(string.Empty, cache.GetCachedDeviceId());
            Assert.IsFalse(File.Exists(DeviceIdFile));
        }

        [Test]
        public void GetCachedDeviceId_NoCachedId_GeneratesAndPersistsGuid()
        {
            var cache = MakeCacheManager();

            var deviceId = cache.GetCachedDeviceId();

            Assert.IsTrue(Guid.TryParse(deviceId, out _));
            Assert.AreEqual(deviceId, File.ReadAllText(DeviceIdFile));
            Assert.AreEqual(deviceId, cache.GetCachedDeviceId());
            Assert.AreEqual(deviceId, MakeCacheManager().GetCachedDeviceId());
        }

        [Test]
        public void SaveDeviceIdToCache_IsReturnedByGetCachedDeviceId()
        {
            var cache = MakeCacheManager();

            cache.SaveDeviceIdToCache("my-device-id");

            Assert.AreEqual("my-device-id", cache.GetCachedDeviceId());
        }

        [Test]
        public void SaveDeviceIdToCache_OverwritesPreviousId()
        {
            var cache = MakeCacheManager();
            cache.SaveDeviceIdToCache("first-device-id-that-is-longer");

            cache.SaveDeviceIdToCache("second");

            Assert.AreEqual("second", cache.GetCachedDeviceId());
        }
    }
}
