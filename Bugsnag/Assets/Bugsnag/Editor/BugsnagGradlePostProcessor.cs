#if UNITY_ANDROID
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor.Android;
using UnityEngine;

namespace BugsnagUnity.Editor
{
    /// <summary>
    /// bugsnag-android needs kotlin-stdlib, which BugSnag bundles as jars. When the Gradle project also resolves
    /// dependencies from Maven (for example the androidx libraries Unity 6 adds for the GameActivity entry point,
    /// EDM4U or a custom Gradle template), those usually pull in another kotlin-stdlib, and the two copies fail the
    /// build with "Duplicate class kotlin...". In that case the bundled jars are removed from the generated
    /// project and kotlin-stdlib is requested from Maven instead, so Gradle resolves a single copy: the highest
    /// version requested, and never lower than the version bugsnag-android needs. kotlin-stdlib is also requested
    /// from Maven when the build has no copy of it at all, such as when the bundled jars are disabled for EDM4U
    /// but no External Dependency Manager is installed to replace them.
    /// </summary>
    public class BugsnagGradlePostProcessor : IPostGenerateGradleAndroidProject
    {
        // Keep in step with the kotlin-stdlib version in the Rakefile and the EDM4U dependency files.
        internal const string KotlinVersion = "1.9.0";

        // The aar that marks BugSnag as part of the build.
        private const string BugsnagAndroidAar = "bugsnag-android-release.aar";

        internal static readonly string[] BundledKotlinJars =
        {
            "kotlin-stdlib.jar",
            "kotlin-stdlib-common.jar",
            "kotlin-annotations.jar",
        };

        // kotlin-stdlib-jdk7/jdk8 were merged into kotlin-stdlib in Kotlin 1.8. androidx still brings in older
        // jdk7/jdk8 artifacts, which duplicate classes now in kotlin-stdlib; requesting jdk8 at the same version
        // replaces them with the empty 1.8+ artifacts.
        internal static readonly string[] MavenKotlinDependencies =
        {
            "org.jetbrains.kotlin:kotlin-stdlib:" + KotlinVersion,
            "org.jetbrains.kotlin:kotlin-stdlib-jdk8:" + KotlinVersion,
        };

        // A Maven coordinate dependency such as: implementation 'group:artifact:version'
        private static readonly Regex MavenDependency = new Regex(
            @"^\s*(implementation|api)\s*\(?\s*['""][^'"":\s]+:[^'"":\s]+:[^'""\s]+['""]",
            RegexOptions.Multiline);

        private static readonly Regex TopLevelDependenciesBlock = new Regex(@"^dependencies\s*\{[^\n]*\n", RegexOptions.Multiline);

        private static readonly HashSet<string> SkippedDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "build", ".gradle", ".cxx", ".utmp", "src", "libs",
        };

        // Run after other post-processors, so dependencies they add are seen.
        public int callbackOrder => 1000;

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            try
            {
                UseMavenKotlin(path);
            }
            catch (Exception e)
            {
                Debug.LogWarning("BugSnag: could not configure kotlin-stdlib for the Android build: " + e.Message);
            }
        }

        /// <summary>
        /// Switches the unityLibrary module at <paramref name="unityLibraryPath"/> to Maven kotlin-stdlib when needed.
        /// Returns true if the project was changed.
        /// </summary>
        internal static bool UseMavenKotlin(string unityLibraryPath)
        {
            var libsDir = Path.Combine(unityLibraryPath, "libs");
            var buildGradle = Path.Combine(unityLibraryPath, "build.gradle");
            var gradleRoot = Directory.GetParent(unityLibraryPath)?.FullName;
            if (gradleRoot == null || !File.Exists(buildGradle) || !File.Exists(Path.Combine(libsDir, BugsnagAndroidAar)))
            {
                return false;
            }
            var hasMavenDependencies = GradleFiles(gradleRoot).Any(file => MavenDependency.IsMatch(File.ReadAllText(file)));
            if (!hasMavenDependencies)
            {
                // No Maven dependencies, so the build may be offline: keep any kotlin-stdlib jar it already has.
                if (Directory.GetFiles(libsDir, "*.jar").Any(jar => Path.GetFileName(jar).IndexOf("kotlin-stdlib", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    return false;
                }
                // Without any kotlin-stdlib, bugsnag-android cannot start, so Maven is the only option left.
                Debug.LogWarning("BugSnag: this Android build has no kotlin-stdlib, which bugsnag-android needs. This happens when " +
                    "'Window > BugSnag > Enable EDM4U Support' is on but no External Dependency Manager is installed. " +
                    "kotlin-stdlib " + KotlinVersion + " will be requested from Maven; install External Dependency Manager or turn the menu off.");
            }

            var changed = false;
            foreach (var jar in BundledKotlinJars.Select(name => Path.Combine(libsDir, name)).Where(File.Exists))
            {
                File.Delete(jar);
                changed = true;
            }

            var gradle = File.ReadAllText(buildGradle);
            var missing = MavenKotlinDependencies.Where(dep => !gradle.Contains("'" + dep + "'") && !gradle.Contains("\"" + dep + "\"")).ToList();
            if (missing.Count > 0)
            {
                var lines = string.Concat(missing.Select(dep => "    implementation '" + dep + "'\n"));
                var block = TopLevelDependenciesBlock.Match(gradle);
                gradle = block.Success
                    ? gradle.Insert(block.Index + block.Length, lines)
                    : gradle + "\ndependencies {\n" + lines + "}\n";
                File.WriteAllText(buildGradle, gradle);
                changed = true;
            }
            if (changed && hasMavenDependencies)
            {
                Debug.Log("BugSnag: this Android build resolves dependencies from Maven, so kotlin-stdlib " + KotlinVersion +
                    " is requested from Maven instead of using the Kotlin libraries bundled with BugSnag.");
            }
            return changed;
        }

        private static IEnumerable<string> GradleFiles(string dir)
        {
            foreach (var file in Directory.GetFiles(dir))
            {
                if (file.EndsWith(".gradle", StringComparison.Ordinal) || file.EndsWith(".gradle.kts", StringComparison.Ordinal))
                {
                    yield return file;
                }
            }
            foreach (var subDir in Directory.GetDirectories(dir))
            {
                if (SkippedDirectories.Contains(Path.GetFileName(subDir)))
                {
                    continue;
                }
                foreach (var file in GradleFiles(subDir))
                {
                    yield return file;
                }
            }
        }
    }
}
#endif
