using NUnit.Framework;
using BugsnagUnity;
using BugsnagUnity.Payload;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.TestTools;
using static BugsnagUnity.BugsnagSettingsObject;

namespace BugsnagUnityTests
{
    [TestFixture]
    public class BugsnagSettingsObjectTests
    {
        private BugsnagSettingsObject _settings;

        [SetUp]
        public void SetUp()
        {
            _settings = ScriptableObject.CreateInstance<BugsnagSettingsObject>();
            _settings.ApiKey = TestConstants.ApiKey;
            // Unity fills serialised arrays in when it loads the asset; a fresh instance may leave them null.
            _settings.DiscardClasses = new string[0];
        }

        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(_settings);
        }

        // ---- Basic fields ----

        [Test]
        public void GetConfig_CopiesApiKeyAndSimpleFields()
        {
            _settings.AutoDetectErrors = false;
            _settings.AutoTrackSessions = false;
            _settings.AppType = "my-app-type";
            _settings.BundleVersion = "42";
            _settings.Context = "my-context";
            _settings.LaunchDurationMillis = 1234;
            _settings.MaximumBreadcrumbs = 50;
            _settings.MaxPersistedEvents = 7;
            _settings.MaxPersistedSessions = 9;
            _settings.MaxReportedThreads = 11;
            _settings.MaxStringValueLength = 500;
            _settings.SendThreads = ThreadSendPolicy.Always;
            _settings.PersistUser = false;
            _settings.ReportExceptionLogsAsHandled = false;
            _settings.SendLaunchCrashesSynchronously = false;
            _settings.SecondsPerUniqueLog = 2.5;
            _settings.VersionCode = 99;
            _settings.GenerateAnonymousId = false;

            var config = _settings.GetConfig();

            Assert.AreEqual(TestConstants.ApiKey, config.ApiKey);
            Assert.IsFalse(config.AutoDetectErrors);
            Assert.IsFalse(config.AutoTrackSessions);
            Assert.AreEqual("my-app-type", config.AppType);
            Assert.AreEqual("42", config.BundleVersion);
            Assert.AreEqual("my-context", config.Context);
            Assert.AreEqual(1234, config.LaunchDurationMillis);
            Assert.AreEqual(50, config.MaximumBreadcrumbs);
            Assert.AreEqual(7, config.MaxPersistedEvents);
            Assert.AreEqual(9, config.MaxPersistedSessions);
            Assert.AreEqual(11, config.MaxReportedThreads);
            Assert.AreEqual(500, config.MaxStringValueLength);
            Assert.AreEqual(ThreadSendPolicy.Always, config.SendThreads);
            Assert.IsFalse(config.PersistUser);
            Assert.IsFalse(config.ReportExceptionLogsAsHandled);
            Assert.IsFalse(config.SendLaunchCrashesSynchronously);
            Assert.AreEqual(TimeSpan.FromSeconds(2.5), config.SecondsPerUniqueLog);
            Assert.AreEqual(99, config.VersionCode);
            Assert.IsFalse(config.GenerateAnonymousId);
        }

        [Test]
        public void GetConfig_CopiesEnabledErrorTypesAndTelemetry()
        {
            _settings.EnabledErrorTypes.OOMs = false;
            _settings.Telemetry = new List<TelemetryType> { TelemetryType.Usage };

            var config = _settings.GetConfig();

            Assert.AreSame(_settings.EnabledErrorTypes, config.EnabledErrorTypes);
            Assert.IsFalse(config.EnabledErrorTypes.OOMs);
            CollectionAssert.AreEqual(new[] { TelemetryType.Usage }, config.Telemetry);
        }

        [Test]
        public void GetConfig_CopiesSwitchCacheSettings()
        {
            _settings.SwitchCacheType = SwitchCacheType.I;
            _settings.SwitchCacheIndex = 3;
            _settings.SwitchCacheMaxSize = 2048;
            _settings.SwitchCacheMountName = "MyMount";

            var config = _settings.GetConfig();

            Assert.AreEqual(SwitchCacheType.I, config.SwitchCacheType);
            Assert.AreEqual(3, config.SwitchCacheIndex);
            Assert.AreEqual(2048, config.SwitchCacheMaxSize);
            Assert.AreEqual("MyMount", config.SwitchCacheMountName);
        }

        // ---- App version / app hang threshold ----

        [Test]
        public void GetConfig_AppVersionSet_IsUsed()
        {
            _settings.AppVersion = "9.9.9";

            Assert.AreEqual("9.9.9", _settings.GetConfig().AppVersion);
        }

        [Test]
        public void GetConfig_AppVersionEmpty_KeepsApplicationVersion()
        {
            _settings.AppVersion = string.Empty;

            Assert.AreEqual(Application.version, _settings.GetConfig().AppVersion);
        }

        [Test]
        public void GetConfig_AppHangThresholdSet_IsUsed()
        {
            _settings.AppHangThresholdMillis = 1000;

            Assert.AreEqual(1000UL, _settings.GetConfig().AppHangThresholdMillis);
        }

        [Test]
        public void GetConfig_AppHangThresholdZero_KeepsDefault()
        {
            _settings.AppHangThresholdMillis = 0;

            Assert.AreEqual(new Configuration(TestConstants.ApiKey).AppHangThresholdMillis, _settings.GetConfig().AppHangThresholdMillis);
        }

        // ---- Enabled breadcrumb types ----

        [Test]
        public void GetConfig_AllBreadcrumbTypesEnabled_IncludesEveryType()
        {
            var config = _settings.GetConfig();

            CollectionAssert.AreEquivalent(
                new[]
                {
                    BreadcrumbType.Navigation, BreadcrumbType.Request, BreadcrumbType.Process, BreadcrumbType.Log,
                    BreadcrumbType.User, BreadcrumbType.State, BreadcrumbType.Error, BreadcrumbType.Manual,
                },
                config.EnabledBreadcrumbTypes);
        }

        [Test]
        public void GetConfig_AllBreadcrumbTypesDisabled_StillIncludesManual()
        {
            _settings.EnabledBreadcrumbTypes = new EditorBreadcrumbTypes
            {
                Error = false,
                Log = false,
                Navigation = false,
                Process = false,
                Request = false,
                State = false,
                User = false,
            };

            var config = _settings.GetConfig();

            CollectionAssert.AreEqual(new[] { BreadcrumbType.Manual }, config.EnabledBreadcrumbTypes);
        }

        [Test]
        public void GetConfig_SomeBreadcrumbTypesDisabled_ExcludesThem()
        {
            _settings.EnabledBreadcrumbTypes.Log = false;
            _settings.EnabledBreadcrumbTypes.Navigation = false;

            var config = _settings.GetConfig();

            CollectionAssert.DoesNotContain(config.EnabledBreadcrumbTypes, BreadcrumbType.Log);
            CollectionAssert.DoesNotContain(config.EnabledBreadcrumbTypes, BreadcrumbType.Navigation);
            CollectionAssert.Contains(config.EnabledBreadcrumbTypes, BreadcrumbType.Error);
            CollectionAssert.Contains(config.EnabledBreadcrumbTypes, BreadcrumbType.Manual);
        }

        // ---- Log level mapping ----

        [TestCase(EditorLogLevel.Exception, LogType.Exception)]
        [TestCase(EditorLogLevel.Error, LogType.Error)]
        [TestCase(EditorLogLevel.Assert, LogType.Assert)]
        [TestCase(EditorLogLevel.Warning, LogType.Warning)]
        [TestCase(EditorLogLevel.Log, LogType.Log)]
        public void GetConfig_MapsLogLevelsToLogType(EditorLogLevel level, LogType expected)
        {
            _settings.BreadcrumbLogLevel = level;
            _settings.NotifyLogLevel = level;

            var config = _settings.GetConfig();

            Assert.AreEqual(expected, config.BreadcrumbLogLevel);
            Assert.AreEqual(expected, config.NotifyLogLevel);
        }

        // ---- Endpoints ----

        [Test]
        public void GetConfig_BothEndpointsSet_UsesCustomEndpoints()
        {
            _settings.NotifyEndpoint = "https://notify.example.com";
            _settings.SessionEndpoint = "https://sessions.example.com";

            var config = _settings.GetConfig();
            config.Endpoints.Configure(TestConstants.ApiKey);

            Assert.AreEqual(new Uri("https://notify.example.com"), config.Endpoints.NotifyEndpoint);
            Assert.AreEqual(new Uri("https://sessions.example.com"), config.Endpoints.SessionEndpoint);
        }

        [Test]
        public void GetConfig_OnlyNotifyEndpointSet_KeepsDefaultEndpoints()
        {
            _settings.NotifyEndpoint = "https://notify.example.com";
            _settings.SessionEndpoint = string.Empty;

            var config = _settings.GetConfig();
            config.Endpoints.Configure(TestConstants.ApiKey);

            Assert.AreEqual(new Uri("https://notify.bugsnag.com"), config.Endpoints.NotifyEndpoint);
            Assert.AreEqual(new Uri("https://sessions.bugsnag.com"), config.Endpoints.SessionEndpoint);
        }

        [Test]
        public void GetConfig_NoEndpointsSet_KeepsDefaultEndpoints()
        {
            var config = _settings.GetConfig();
            config.Endpoints.Configure(TestConstants.ApiKey);

            Assert.AreEqual(new Uri("https://notify.bugsnag.com"), config.Endpoints.NotifyEndpoint);
            Assert.AreEqual(new Uri("https://sessions.bugsnag.com"), config.Endpoints.SessionEndpoint);
        }

        // ---- Release stages ----

        [Test]
        public void GetConfig_ReleaseStageSet_IsUsed()
        {
            _settings.ReleaseStage = "staging";

            Assert.AreEqual("staging", _settings.GetConfig().ReleaseStage);
        }

        [Test]
        public void GetConfig_ReleaseStageEmpty_UsesBuildType()
        {
            _settings.ReleaseStage = string.Empty;

            var expected = Debug.isDebugBuild ? "development" : "production";
            Assert.AreEqual(expected, _settings.GetConfig().ReleaseStage);
        }

        [Test]
        public void GetConfig_EnabledReleaseStagesSet_AreUsed()
        {
            _settings.EnabledReleaseStages = new[] { "production", "staging" };

            CollectionAssert.AreEqual(new[] { "production", "staging" }, _settings.GetConfig().EnabledReleaseStages);
        }

        [Test]
        public void GetConfig_EnabledReleaseStagesEmpty_LeavesDefault()
        {
            _settings.EnabledReleaseStages = new string[0];

            Assert.AreEqual(new Configuration(TestConstants.ApiKey).EnabledReleaseStages, _settings.GetConfig().EnabledReleaseStages);
        }

        [Test]
        public void GetConfig_EnabledReleaseStagesNull_LeavesDefault()
        {
            _settings.EnabledReleaseStages = null;

            Assert.AreEqual(new Configuration(TestConstants.ApiKey).EnabledReleaseStages, _settings.GetConfig().EnabledReleaseStages);
        }

        // ---- Redacted keys / discard classes ----

        [Test]
        public void GetConfig_RedactedKeys_AreAddedAsRegexes()
        {
            _settings.RedactedKeys = new[] { "secret", "token.*" };

            var config = _settings.GetConfig();

            Assert.IsTrue(config.KeyIsRedacted("secret"));
            Assert.IsTrue(config.KeyIsRedacted("token_value"));
            Assert.IsFalse(config.KeyIsRedacted("public"));
        }

        [Test]
        public void GetConfig_InvalidRedactedKey_LogsErrorAndSkipsIt()
        {
            _settings.RedactedKeys = new[] { "[", "valid" };
            LogAssert.Expect(LogType.Error, new Regex("Invalid Regex pattern for redacted key"));

            var config = _settings.GetConfig();

            Assert.IsTrue(config.KeyIsRedacted("valid"));
            Assert.IsFalse(config.RedactedKeys.Any(r => r.ToString() == "["));
        }

        [Test]
        public void GetConfig_DiscardClasses_AreAddedAsRegexes()
        {
            _settings.DiscardClasses = new[] { "System.IO.*", "MyException" };

            var config = _settings.GetConfig();

            CollectionAssert.AreEqual(new[] { "System.IO.*", "MyException" }, config.DiscardClasses.Select(r => r.ToString()));
        }

        [Test]
        public void GetConfig_InvalidDiscardClass_LogsErrorAndSkipsIt()
        {
            _settings.DiscardClasses = new[] { "(", "Valid" };
            LogAssert.Expect(LogType.Error, new Regex("Invalid Regex pattern for discard class"));

            var config = _settings.GetConfig();

            CollectionAssert.AreEqual(new[] { "Valid" }, config.DiscardClasses.Select(r => r.ToString()));
        }

        // ---- Loading from Resources ----

        [Test]
        public void LoadBuildTimeSettingsObject_LoadsProjectSettingsAsset()
        {
            Assert.IsNotNull(BugsnagSettingsObject.LoadBuildTimeSettingsObject());
        }

        [Test]
        public void LoadConfiguration_BuildsConfigFromProjectSettingsAsset()
        {
            var asset = BugsnagSettingsObject.LoadBuildTimeSettingsObject();

            var config = BugsnagSettingsObject.LoadConfiguration();

            Assert.IsNotNull(config);
            Assert.AreEqual(asset.ApiKey, config.ApiKey);
            Assert.AreEqual(asset.MaxPersistedEvents, config.MaxPersistedEvents);
        }
    }
}
