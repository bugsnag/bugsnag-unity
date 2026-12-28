using NUnit.Framework;
using BugsnagUnity;
using BugsnagUnity.Payload;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Text;

namespace BugsnagUnityTests
{
    [TestFixture]
    public class DeliveryTests
    {
        private const string TruncationMessageSuffix = "CHARS TRUNCATED***";
        private const string BreadcrumbTruncationSuffix = "to reduce payload size";

        internal static Configuration MakeConfig(int maxStringValueLength = 10000)
        {
            var config = new Configuration(TestConstants.ApiKey);
            config.Endpoints.Configure(TestConstants.ApiKey);
            config.MaxStringValueLength = maxStringValueLength;
            return config;
        }

        private static Delivery MakeDelivery(Configuration config)
        {
            // Client, CacheManager and PayloadManager are only used once a payload is pushed
            // to the server, which never happens in edit mode unit tests.
            return new Delivery(null, config, null, null);
        }

        internal static Event MakeEvent(
            Metadata metadata = null,
            List<Breadcrumb> breadcrumbs = null,
            HandledState handledState = null)
        {
            return new Event(
                "test-context",
                metadata ?? new Metadata(),
                new AppWithState(new Dictionary<string, object>()),
                new DeviceWithState(new Dictionary<string, object>()),
                new User(),
                new[] { new Error("TestError", "test message", new StackTraceLine[0]) },
                handledState ?? HandledState.ForHandledException(),
                breadcrumbs ?? new List<Breadcrumb>(),
                null,
                TestConstants.ApiKey,
                new OrderedDictionary(),
                null
            );
        }

        private static Report MakeReport(Configuration config, Event ev)
        {
            var report = new Report(config, ev);
            // Deliver() does this before serialising; without it the event is not in the body.
            report.ApplyEventsArray();
            return report;
        }

        private static Dictionary<string, object> MakeCrumbPayload(string type, Dictionary<string, object> metadata = null)
        {
            return new Dictionary<string, object>
            {
                { "type", type },
                { "name", "crumb-" + type },
                { "timestamp", "2026-01-01T00:00:00Z" },
                { "metaData", metadata ?? new Dictionary<string, object>() },
            };
        }

        private static string Body(byte[] body) => Encoding.UTF8.GetString(body);

        private static int SerializedLength(object payload)
        {
            using (var stream = new MemoryStream())
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                SimpleJson.SerializeObject(payload, writer);
                writer.Flush();
                return (int)stream.Length;
            }
        }

        // ---- Hash ----

        [Test]
        public void Hash_ReturnsLowercaseSha1Hex()
        {
            var delivery = MakeDelivery(MakeConfig());
            Assert.AreEqual("a9993e364706816aba3e25717850c26c9cd0d89d", delivery.Hash(Encoding.UTF8.GetBytes("abc")));
        }

        [Test]
        public void Hash_EmptyInput_ReturnsSha1OfEmptyString()
        {
            var delivery = MakeDelivery(MakeConfig());
            Assert.AreEqual("da39a3ee5e6b4b0d3255bfef95601890afd80709", delivery.Hash(new byte[0]));
        }

        // ---- TruncateStringsInDictionary ----

        [Test]
        public void TruncateStringsInDictionary_LongString_IsTruncatedWithMessage()
        {
            var delivery = MakeDelivery(MakeConfig(10));
            var section = new Dictionary<string, object> { { "key", new string('a', 100) } };

            Assert.IsTrue(delivery.TruncateStringsInDictionary(section));
            Assert.AreEqual(new string('a', 10) + "***90 CHARS TRUNCATED***", section["key"]);
        }

        [Test]
        public void TruncateStringsInDictionary_ShortString_IsUnchanged()
        {
            var delivery = MakeDelivery(MakeConfig(10));
            var section = new Dictionary<string, object> { { "key", "short" } };

            Assert.IsFalse(delivery.TruncateStringsInDictionary(section));
            Assert.AreEqual("short", section["key"]);
        }

        [Test]
        public void TruncateStringsInDictionary_StringBarelyOverLimit_IsKeptWhenMessageWouldBeLonger()
        {
            // Removing 5 chars would add a 23 char message, so the original is kept.
            var delivery = MakeDelivery(MakeConfig(10));
            var original = new string('b', 15);
            var section = new Dictionary<string, object> { { "key", original } };

            delivery.TruncateStringsInDictionary(section);

            Assert.AreEqual(original, section["key"]);
        }

        [Test]
        public void TruncateStringsInDictionary_NonStringValues_AreIgnored()
        {
            var delivery = MakeDelivery(MakeConfig(1));
            var section = new Dictionary<string, object>
            {
                { "int", 123456789 },
                { "bool", true },
                { "double", 1.5d },
            };

            Assert.IsFalse(delivery.TruncateStringsInDictionary(section));
            Assert.AreEqual(123456789, section["int"]);
        }

        [Test]
        public void TruncateStringsInDictionary_StringArray_IsTruncated()
        {
            var delivery = MakeDelivery(MakeConfig(10));
            var array = new[] { new string('a', 100), "short" };
            var section = new Dictionary<string, object> { { "key", array } };

            Assert.IsTrue(delivery.TruncateStringsInDictionary(section));
            StringAssert.EndsWith(TruncationMessageSuffix, array[0]);
            Assert.AreEqual("short", array[1]);
        }

        [Test]
        public void TruncateStringsInDictionary_StringList_IsTruncated()
        {
            var delivery = MakeDelivery(MakeConfig(10));
            var list = new List<string> { new string('a', 100), "short" };
            var section = new Dictionary<string, object> { { "key", list } };

            Assert.IsTrue(delivery.TruncateStringsInDictionary(section));
            StringAssert.EndsWith(TruncationMessageSuffix, list[0]);
            Assert.AreEqual("short", list[1]);
        }

        [Test]
        public void TruncateStringsInDictionary_StringDictionary_IsTruncated()
        {
            var delivery = MakeDelivery(MakeConfig(10));
            var dict = new Dictionary<string, string> { { "long", new string('a', 100) }, { "short", "short" } };
            var section = new Dictionary<string, object> { { "key", dict } };

            Assert.IsTrue(delivery.TruncateStringsInDictionary(section));
            StringAssert.EndsWith(TruncationMessageSuffix, dict["long"]);
            Assert.AreEqual("short", dict["short"]);
        }

        [Test]
        public void TruncateStringsInDictionary_NestedDictionary_IsTruncated()
        {
            var delivery = MakeDelivery(MakeConfig(10));
            var nested = new Dictionary<string, object> { { "inner", new string('a', 100) } };
            var section = new Dictionary<string, object> { { "outer", nested } };

            // The return value is not asserted: the nested branch currently drops the child's result
            // (known issue, see PLAT-18051), so only the truncated value itself is checked here.
            delivery.TruncateStringsInDictionary(section);

            StringAssert.EndsWith(TruncationMessageSuffix, (string)nested["inner"]);
        }

        [Test]
        public void TruncateStringsInDictionary_JsonArray_TruncatesOnlyStrings()
        {
            var delivery = MakeDelivery(MakeConfig(10));
            var jsonArray = new JsonArray { new string('a', 100), 42 };
            var section = new Dictionary<string, object> { { "key", jsonArray } };

            Assert.IsTrue(delivery.TruncateStringsInDictionary(section));
            StringAssert.EndsWith(TruncationMessageSuffix, (string)jsonArray[0]);
            Assert.AreEqual(42, jsonArray[1]);
        }

        [Test]
        public void TruncateStringsInDictionary_ObjectList_TruncatesOnlyStrings()
        {
            var delivery = MakeDelivery(MakeConfig(10));
            var list = new List<object> { new string('a', 100), 42 };
            var section = new Dictionary<string, object> { { "key", list } };

            Assert.IsTrue(delivery.TruncateStringsInDictionary(section));
            StringAssert.EndsWith(TruncationMessageSuffix, (string)list[0]);
            Assert.AreEqual(42, list[1]);
        }

        [Test]
        public void TruncateStringsInDictionary_OtherIList_TruncatesOnlyStrings()
        {
            var delivery = MakeDelivery(MakeConfig(10));
            var objectArray = new object[] { new string('a', 100), 42 };
            var arrayList = new ArrayList { new string('a', 100), "short" };
            var section = new Dictionary<string, object>
            {
                { "objectArray", objectArray },
                { "arrayList", arrayList },
            };

            Assert.IsTrue(delivery.TruncateStringsInDictionary(section));
            StringAssert.EndsWith(TruncationMessageSuffix, (string)objectArray[0]);
            Assert.AreEqual(42, objectArray[1]);
            StringAssert.EndsWith(TruncationMessageSuffix, (string)arrayList[0]);
            Assert.AreEqual("short", arrayList[1]);
        }

        // ---- TruncateMetadata ----

        [Test]
        public void TruncateMetadata_TruncatesEventAndBreadcrumbMetadata()
        {
            var delivery = MakeDelivery(MakeConfig(10));
            var eventSection = new Dictionary<string, object> { { "key", new string('a', 100) } };
            var crumbMetadata = new Dictionary<string, object> { { "key", new string('b', 100) } };
            var @event = new Dictionary<string, object>
            {
                { "metaData", new Dictionary<string, object> { { "custom", eventSection } } },
                { "breadcrumbs", new[] { MakeCrumbPayload("log", crumbMetadata) } },
            };

            Assert.IsTrue(delivery.TruncateMetadata(@event));
            StringAssert.EndsWith(TruncationMessageSuffix, (string)eventSection["key"]);
            StringAssert.EndsWith(TruncationMessageSuffix, (string)crumbMetadata["key"]);
        }

        [Test]
        public void TruncateMetadata_OnlyBreadcrumbMetadataTooLong_ReturnsTrue()
        {
            var delivery = MakeDelivery(MakeConfig(10));
            var crumbMetadata = new Dictionary<string, object> { { "key", new string('b', 100) } };
            var @event = new Dictionary<string, object>
            {
                { "metaData", new Dictionary<string, object> { { "custom", new Dictionary<string, object> { { "k", "v" } } } } },
                { "breadcrumbs", new[] { MakeCrumbPayload("log", crumbMetadata) } },
            };

            Assert.IsTrue(delivery.TruncateMetadata(@event));
        }

        [Test]
        public void TruncateMetadata_NothingTooLong_ReturnsFalse()
        {
            var delivery = MakeDelivery(MakeConfig(10));
            var @event = new Dictionary<string, object>
            {
                { "metaData", new Dictionary<string, object> { { "custom", new Dictionary<string, object> { { "k", "v" } } } } },
                { "breadcrumbs", new[] { MakeCrumbPayload("log") } },
            };

            Assert.IsFalse(delivery.TruncateMetadata(@event));
        }

        // ---- RemoveUserMetadata ----

        [Test]
        public void RemoveUserMetadata_RemovesAllSectionsExceptAppAndDevice()
        {
            var delivery = MakeDelivery(MakeConfig());
            var metadata = new Dictionary<string, object>
            {
                { "app", new Dictionary<string, object>() },
                { "device", new Dictionary<string, object>() },
                { "custom", new Dictionary<string, object>() },
                { "other", new Dictionary<string, object>() },
            };
            var @event = new Dictionary<string, object> { { "metaData", metadata } };

            Assert.IsTrue(delivery.RemoveUserMetadata(@event));
            CollectionAssert.AreEquivalent(new[] { "app", "device" }, metadata.Keys);
        }

        [Test]
        public void RemoveUserMetadata_OnlyAppAndDevice_ReturnsFalse()
        {
            var delivery = MakeDelivery(MakeConfig());
            var metadata = new Dictionary<string, object>
            {
                { "app", new Dictionary<string, object>() },
                { "device", new Dictionary<string, object>() },
            };
            var @event = new Dictionary<string, object> { { "metaData", metadata } };

            Assert.IsFalse(delivery.RemoveUserMetadata(@event));
            Assert.AreEqual(2, metadata.Count);
        }

        // ---- RemoveAllBreadcrumbs ----

        [Test]
        public void RemoveAllBreadcrumbs_ReplacesWithSingleStateBreadcrumb()
        {
            var delivery = MakeDelivery(MakeConfig());
            var @event = new Dictionary<string, object>
            {
                { "breadcrumbs", new[] { MakeCrumbPayload("log"), MakeCrumbPayload("user"), MakeCrumbPayload("manual") } },
            };

            Assert.IsTrue(delivery.RemoveAllBreadcrumbs(@event));

            var crumbs = (Dictionary<string, object>[])@event["breadcrumbs"];
            Assert.AreEqual(1, crumbs.Length);
            Assert.AreEqual("state", crumbs[0]["type"]);
            Assert.AreEqual("Removed, along with 3 older breadcrumbs, to reduce payload size", crumbs[0]["name"]);
            Assert.IsTrue(crumbs[0].ContainsKey("timestamp"));
        }

        [Test]
        public void RemoveAllBreadcrumbs_NoBreadcrumbs_ReturnsFalse()
        {
            var delivery = MakeDelivery(MakeConfig());
            var empty = new Dictionary<string, object>[0];
            var @event = new Dictionary<string, object> { { "breadcrumbs", empty } };

            Assert.IsFalse(delivery.RemoveAllBreadcrumbs(@event));
            Assert.AreSame(empty, @event["breadcrumbs"]);
        }

        // ---- TruncateBreadcrumbs ----

        [Test]
        public void TruncateBreadcrumbs_RemovesFromEndUntilEnoughBytesRemoved()
        {
            var delivery = MakeDelivery(MakeConfig());
            var @event = new Dictionary<string, object>
            {
                { "breadcrumbs", new[] { MakeCrumbPayload("a"), MakeCrumbPayload("b"), MakeCrumbPayload("c"), MakeCrumbPayload("d") } },
            };

            // Any single breadcrumb is more than 1 byte, so exactly one is removed.
            Assert.IsTrue(delivery.TruncateBreadcrumbs(@event, 1));

            var crumbs = (Dictionary<string, object>[])@event["breadcrumbs"];
            Assert.AreEqual(4, crumbs.Length);
            CollectionAssert.AreEqual(new[] { "a", "b", "c" }, crumbs.Take(3).Select(c => c["type"]));
            Assert.AreEqual("d", crumbs[3]["type"]);
            Assert.AreEqual("Removed, along with 1 older breadcrumbs, to reduce payload size", crumbs[3]["name"]);
        }

        [Test]
        public void TruncateBreadcrumbs_LargeByteCount_RemovesAllAndAddsSummary()
        {
            var delivery = MakeDelivery(MakeConfig());
            var @event = new Dictionary<string, object>
            {
                { "breadcrumbs", new[] { MakeCrumbPayload("a"), MakeCrumbPayload("b"), MakeCrumbPayload("c") } },
            };

            Assert.IsTrue(delivery.TruncateBreadcrumbs(@event, int.MaxValue));

            var crumbs = (Dictionary<string, object>[])@event["breadcrumbs"];
            Assert.AreEqual(1, crumbs.Length);
            // The summary takes the type of the last (oldest) breadcrumb removed.
            Assert.AreEqual("a", crumbs[0]["type"]);
            Assert.AreEqual("Removed, along with 3 older breadcrumbs, to reduce payload size", crumbs[0]["name"]);
        }

        [Test]
        public void TruncateBreadcrumbs_NoBreadcrumbs_ReturnsFalse()
        {
            var delivery = MakeDelivery(MakeConfig());
            var @event = new Dictionary<string, object> { { "breadcrumbs", new Dictionary<string, object>[0] } };

            Assert.IsFalse(delivery.TruncateBreadcrumbs(@event, 100));
        }

        // ---- PrepareEventBody ----

        [Test]
        public void PrepareEventBody_SmallPayload_IsNotModified()
        {
            var config = MakeConfig();
            var metadata = new Metadata();
            metadata.AddMetadata("custom", "key", "value");
            var report = MakeReport(config, MakeEvent(metadata, new List<Breadcrumb>
            {
                new Breadcrumb("crumb", new Dictionary<string, object>(), BreadcrumbType.Manual),
            }));

            var body = Body(MakeDelivery(config).PrepareEventBody(report));

            StringAssert.Contains("\"value\"", body);
            StringAssert.Contains("\"crumb\"", body);
            StringAssert.DoesNotContain(TruncationMessageSuffix, body);
            StringAssert.DoesNotContain(BreadcrumbTruncationSuffix, body);
        }

        [Test]
        public void PrepareEventBody_OversizedMetadata_TruncatesStrings()
        {
            var config = MakeConfig();
            var metadata = new Metadata();
            metadata.AddMetadata("custom", "huge", new string('x', Delivery.MAX_PAYLOAD_BYTES + 100000));
            var report = MakeReport(config, MakeEvent(metadata));

            var body = MakeDelivery(config).PrepareEventBody(report);

            Assert.LessOrEqual(body.Length, Delivery.MAX_PAYLOAD_BYTES);
            StringAssert.Contains("***1090000 CHARS TRUNCATED***", Body(body));
        }

        [Test]
        public void PrepareEventBody_OversizedBreadcrumbs_RemovesBreadcrumbs()
        {
            var config = MakeConfig();
            var breadcrumbs = new List<Breadcrumb>();
            // Each value is below MaxStringValueLength, so only breadcrumb removal can shrink the payload.
            for (var i = 0; i < 150; i++)
            {
                breadcrumbs.Add(new Breadcrumb("crumb" + i,
                    new Dictionary<string, object> { { "data", new string('y', 9000) } },
                    BreadcrumbType.Log));
            }
            var report = MakeReport(config, MakeEvent(breadcrumbs: breadcrumbs));
            var delivery = MakeDelivery(config);
            var originalLength = SerializedLength(report);
            Assert.Greater(originalLength, Delivery.MAX_PAYLOAD_BYTES);

            var body = delivery.PrepareEventBody(report);

            Assert.Less(body.Length, originalLength);
            Assert.LessOrEqual(body.Length, Delivery.MAX_PAYLOAD_BYTES);
            var text = Body(body);
            StringAssert.Contains(BreadcrumbTruncationSuffix, text);
            StringAssert.Contains("\"crumb0\"", text);
            StringAssert.DoesNotContain("\"crumb149\"", text);
            StringAssert.DoesNotContain(TruncationMessageSuffix, text);
        }

        // ---- PrepareEventBodySimple ----

        [Test]
        public void PrepareEventBodySimple_SmallPayload_IsNotModified()
        {
            var config = MakeConfig();
            var metadata = new Metadata();
            metadata.AddMetadata("custom", "key", "value");
            var report = MakeReport(config, MakeEvent(metadata, new List<Breadcrumb>
            {
                new Breadcrumb("crumb", new Dictionary<string, object>(), BreadcrumbType.Manual),
            }));
            var delivery = MakeDelivery(config);

            var simple = delivery.PrepareEventBodySimple(report);
            var full = delivery.PrepareEventBody(report);

            CollectionAssert.AreEqual(full, simple);
            StringAssert.Contains("\"crumb\"", Body(simple));
        }

        // ---- Deliver / on-send callbacks ----

        [Test]
        public void Deliver_NoCallbacks_PreparesEventsArray()
        {
            var config = MakeConfig();
            var report = new Report(config, MakeEvent());

            MakeDelivery(config).Deliver(report);

            Assert.IsTrue(report.ContainsKey("events"));
        }

        [Test]
        public void Deliver_CallbackReturnsFalse_StopsDeliveryAndLaterCallbacks()
        {
            var config = MakeConfig();
            var secondCalled = false;
            config.AddOnSendError(e => false);
            config.AddOnSendError(e => { secondCalled = true; return true; });
            var report = new Report(config, MakeEvent());

            MakeDelivery(config).Deliver(report);

            Assert.IsFalse(secondCalled);
            Assert.IsFalse(report.ContainsKey("events"));
        }

        [Test]
        public void Deliver_CallbackThrows_NextCallbackStillRunsAndEventIsDelivered()
        {
            var config = MakeConfig();
            var secondCalled = false;
            config.AddOnSendError(e => throw new InvalidOperationException("boom"));
            config.AddOnSendError(e => { secondCalled = true; return true; });
            var report = new Report(config, MakeEvent());

            Assert.DoesNotThrow(() => MakeDelivery(config).Deliver(report));

            Assert.IsTrue(secondCalled);
            Assert.IsTrue(report.ContainsKey("events"));
        }

        [Test]
        public void Deliver_CallbackChangesUnhandled_MarksUnhandledOverridden()
        {
            var config = MakeConfig();
            config.AddOnSendError(e => { e.Unhandled = true; return true; });
            var ev = MakeEvent(handledState: HandledState.ForHandledException());
            var report = new Report(config, ev);

            MakeDelivery(config).Deliver(report);

            Assert.IsTrue(ev.Unhandled);
            var severityReason = (IDictionary<string, object>)ev.Payload["severityReason"];
            Assert.AreEqual(true, severityReason["unhandledOverridden"]);
        }

        [Test]
        public void Deliver_CallbackLeavesUnhandled_DoesNotMarkOverridden()
        {
            var config = MakeConfig();
            config.AddOnSendError(e => true);
            var ev = MakeEvent(handledState: HandledState.ForHandledException());
            var report = new Report(config, ev);

            MakeDelivery(config).Deliver(report);

            Assert.IsFalse(ev.Unhandled);
            var severityReason = (IDictionary<string, object>)ev.Payload["severityReason"];
            Assert.AreEqual(false, severityReason["unhandledOverridden"]);
        }

        [Test]
        public void Deliver_RedactsMetadataKeys()
        {
            var config = MakeConfig();
            var metadata = new Metadata();
            metadata.AddMetadata("custom", "password", "secret");
            metadata.AddMetadata("custom", "visible", "shown");
            var report = new Report(config, MakeEvent(metadata));

            MakeDelivery(config).Deliver(report);

            Assert.AreEqual("[REDACTED]", metadata.GetMetadata("custom", "password"));
            Assert.AreEqual("shown", metadata.GetMetadata("custom", "visible"));
        }

        [Test]
        public void Deliver_SessionPayload_DoesNotThrow()
        {
            var config = MakeConfig();
            var session = new Session();
            session.App = new App(new Dictionary<string, object>());
            session.Device = new Device(new Dictionary<string, object>());
            session.SetUser("u1", "u@test.com", "User");
            var sessionReport = new SessionReport(config, session);

            Assert.DoesNotThrow(() => MakeDelivery(config).Deliver(sessionReport));
        }
    }

    // ProcessCachedItems reads payloads that failed to send earlier back out of the real on-disk cache.
    [TestFixture]
    public class DeliveryCachedPayloadTests
    {
        private TemporaryBugsnagCacheDirectory _cacheScope;
        private Configuration _config;
        private CacheManager _cache;
        private Delivery _delivery;

        [SetUp]
        public void SetUp()
        {
            _cacheScope = new TemporaryBugsnagCacheDirectory();
            _config = DeliveryTests.MakeConfig();
            _cache = new CacheManager(_config);
            _delivery = new Delivery(null, _config, _cache, null);
        }

        [TearDown]
        public void TearDown()
        {
            _cacheScope.Dispose();
        }

        private static string ToJson(object payload)
        {
            using (var stream = new MemoryStream())
            using (var reader = new StreamReader(stream))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                SimpleJson.SerializeObject(payload, writer);
                writer.Flush();
                stream.Position = 0;
                return reader.ReadToEnd();
            }
        }

        // Runs the coroutine until it finishes, or until it yields to wait for a delivery.
        private static bool RunUntilDeliveryOrEnd(IEnumerator routine)
        {
            return routine.MoveNext();
        }

        [Test]
        public void ProcessCachedEvents_CorruptJson_IsRemoved()
        {
            _cache.SaveEventToCache("corrupt-event", "this is not json");

            Assert.IsFalse(RunUntilDeliveryOrEnd(_delivery.ProcessCachedItems(typeof(Report))));
            CollectionAssert.IsEmpty(_cache.GetCachedEventIds());
        }

        [Test]
        public void ProcessCachedEvents_JsonThatIsNotAReport_IsRemoved()
        {
            _cache.SaveEventToCache("not-a-report", "{}");

            Assert.IsFalse(RunUntilDeliveryOrEnd(_delivery.ProcessCachedItems(typeof(Report))));
            CollectionAssert.IsEmpty(_cache.GetCachedEventIds());
        }

        [Test]
        public void ProcessCachedEvents_EmptyFile_IsSkippedAndKept()
        {
            _cache.SaveEventToCache("empty-event", string.Empty);

            Assert.IsFalse(RunUntilDeliveryOrEnd(_delivery.ProcessCachedItems(typeof(Report))));
            CollectionAssert.AreEqual(new[] { "empty-event" }, _cache.GetCachedEventIds());
        }

        [Test]
        public void ProcessCachedEvents_ValidReport_IsDeliveredAndKeptUntilSent()
        {
            var report = new Report(_config, DeliveryTests.MakeEvent());
            _cache.SaveEventToCache(report.Id, ToJson(report.GetSerialisablePayload()));

            var routine = _delivery.ProcessCachedItems(typeof(Report));

            // The coroutine waits for the delivery to finish before moving on to the next payload.
            Assert.IsTrue(RunUntilDeliveryOrEnd(routine));
            Assert.IsInstanceOf<UnityEngine.WaitUntil>(routine.Current);
            CollectionAssert.AreEqual(new[] { report.Id }, _cache.GetCachedEventIds());
        }

        [Test]
        public void ProcessCachedSessions_CorruptJson_IsRemoved()
        {
            _cache.SaveSessionToCache("corrupt-session", "this is not json");

            Assert.IsFalse(RunUntilDeliveryOrEnd(_delivery.ProcessCachedItems(typeof(SessionReport))));
            CollectionAssert.IsEmpty(_cache.GetCachedSessionIds());
        }

        [Test]
        public void ProcessCachedSessions_JsonThatIsNotASession_IsRemoved()
        {
            _cache.SaveSessionToCache("not-a-session", "{}");

            Assert.IsFalse(RunUntilDeliveryOrEnd(_delivery.ProcessCachedItems(typeof(SessionReport))));
            CollectionAssert.IsEmpty(_cache.GetCachedSessionIds());
        }

        [Test]
        public void ProcessCachedSessions_ValidSession_IsDeliveredAndKeptUntilSent()
        {
            _cache.SaveSessionToCache("valid-session", "{\"id\":\"valid-session\"}");

            var routine = _delivery.ProcessCachedItems(typeof(SessionReport));

            Assert.IsTrue(RunUntilDeliveryOrEnd(routine));
            CollectionAssert.AreEqual(new[] { "valid-session" }, _cache.GetCachedSessionIds());
        }

        [Test]
        public void ProcessCachedItems_NothingCached_FinishesImmediately()
        {
            Assert.IsFalse(RunUntilDeliveryOrEnd(_delivery.ProcessCachedItems(typeof(Report))));
            Assert.IsFalse(RunUntilDeliveryOrEnd(_delivery.ProcessCachedItems(typeof(SessionReport))));
        }
    }
}
