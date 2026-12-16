using System;
using System.Runtime.InteropServices;
using System.Text;
using BugsnagUnity;
using NUnit.Framework;

namespace BugsnagUnityTests
{
    [TestFixture]
    public class Il2cppUtilsTests
    {
        // nulTerminated: false simulates the IL2CPP off-by-one (NUL slot holds garbage)
        private static int Measure(string value, bool nulTerminated = true, byte[] trailing = null, byte nulSlot = (byte)'X')
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            trailing = trailing ?? new byte[0];
            var size = bytes.Length + 1 + trailing.Length;
            var ptr = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.Copy(bytes, 0, ptr, bytes.Length);
                Marshal.WriteByte(ptr, bytes.Length, nulTerminated ? (byte)0 : nulSlot);
                if (trailing.Length > 0)
                {
                    Marshal.Copy(trailing, 0, IntPtr.Add(ptr, bytes.Length + 1), trailing.Length);
                }
                return Il2cppUtils.FindStringTerminator(ptr, ".so");
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
        }

        private const string PlainPath = "/data/app/~~abc==/com.example.game-xyz==/lib/arm64/libil2cpp.so";
        private const string SoPackagePath = "/data/app/~~abc==/com.so.myapp-xyz==/lib/arm64/libil2cpp.so";
        private const string SoDirPath = "/data/app/com.so/lib/arm64/libil2cpp.so";
        private const string ApkPath = "/data/app/~~abc==/com.so.test-xyz==/base.apk!/lib/arm64-v8a/libil2cpp.so";
        private const string LibSoPackagePath = "/data/app/~~abc==/lib.so.zynga-xyz==/lib/arm64/libil2cpp.so";
        private const string ComLibSoPackagePath = "/data/app/~~abc==/com.lib.so.zynga-xyz==/lib/arm64/libil2cpp.so";
        private const string ComLibsoPackagePath = "/data/app/com.libso.zynga-1/lib/arm/libil2cpp.so";
        private const string LibSoappPackagePath = "/data/app/lib.soapp-xyz==/lib/arm64/libil2cpp.so";
        private const string LibSoUnderscorePackagePath = "/data/app/~~abc==/lib.so_myapp-xyz==/lib/arm64/libil2cpp.so";

        [Test]
        public void NullPointerReturnsZero()
        {
            Assert.AreEqual(0, Il2cppUtils.FindStringTerminator(IntPtr.Zero, ".so"));
        }

        [TestCase(PlainPath)]
        [TestCase(SoPackagePath)]
        [TestCase(SoDirPath)]
        [TestCase(ApkPath)]
        [TestCase(LibSoPackagePath)]
        [TestCase(ComLibSoPackagePath)]
        [TestCase(ComLibsoPackagePath)]
        [TestCase(LibSoappPackagePath)]
        [TestCase(LibSoUnderscorePackagePath)]
        public void NulTerminatedPathReturnsFullLength(string path)
        {
            Assert.AreEqual(path.Length, Measure(path));
        }

        [TestCase(PlainPath)]
        [TestCase(SoPackagePath)]
        [TestCase(SoDirPath)]
        [TestCase(ApkPath)]
        [TestCase(LibSoPackagePath)]
        [TestCase(ComLibSoPackagePath)]
        [TestCase(ComLibsoPackagePath)]
        [TestCase(LibSoappPackagePath)]
        [TestCase(LibSoUnderscorePackagePath)]
        public void UnterminatedPathStopsAtLibraryExtension(string path)
        {
            Assert.AreEqual(path.Length, Measure(path, nulTerminated: false, trailing: Encoding.ASCII.GetBytes("garbage\0")));
        }

        [Test]
        public void SoPackageNameIsNotTruncated()
        {
            var length = Measure(SoPackagePath, nulTerminated: false, trailing: new byte[] { 0 });
            Assert.AreEqual(SoPackagePath, SoPackagePath.Substring(0, length));
            Assert.AreNotEqual("/data/app/~~abc==/com.so", SoPackagePath.Substring(0, length));
        }

        [TestCase(PlainPath, '-', "garbage\0")]
        [TestCase(SoPackagePath, '.', "garbage\0")]
        [TestCase(LibSoPackagePath, '.', "\u0001")]
        [TestCase(ComLibSoPackagePath, '-', "abc\0")]
        [TestCase(LibSoappPackagePath, 'a', "pp/x\0")]
        [TestCase(ApkPath, '_', "myapp\0")]
        [TestCase(PlainPath, '/', "abc\0")]
        [TestCase(SoPackagePath, '/', "abc\0")]
        public void UnterminatedPathIgnoresPathLikeGarbage(string path, char nulSlot, string trailing)
        {
            Assert.AreEqual(path.Length, Measure(path, nulTerminated: false, trailing: Encoding.ASCII.GetBytes(trailing), nulSlot: (byte)nulSlot));
        }

        [Test]
        public void SingleCharacterTerminatorIsMatched()
        {
            var bytes = Encoding.ASCII.GetBytes("/lib/abc!xyz\0");
            var ptr = Marshal.AllocHGlobal(bytes.Length);
            try
            {
                Marshal.Copy(bytes, 0, ptr, bytes.Length);
                Assert.AreEqual("/lib/abc!".Length, Il2cppUtils.FindStringTerminator(ptr, "!"));
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
        }

        [Test]
        public void PathWithoutSoExtensionStopsAtNul()
        {
            const string path = "/data/app/com.example/lib/arm64/libil2cpp";
            Assert.AreEqual(path.Length, Measure(path));
        }

        [Test]
        public void PathWithoutSoExtensionStopsAtNonPrintableByte()
        {
            const string path = "/data/app/com.example/lib/arm64/libil2cpp";
            Assert.AreEqual(path.Length, Measure(path, nulTerminated: false, trailing: new byte[] { 0 }, nulSlot: 0x01));
        }

        // Outside an app install directory the path ends at the first ".so", so garbage is never added
        [TestCase("/system/vendor/il2cpp.so", '/', "x.so\0")]
        [TestCase("/data/local/tmp/libil2cpp.so", '.', "so/abc.so\0")]
        public void PathOutsideAppDirectoryIgnoresGarbage(string path, char nulSlot, string trailing)
        {
            Assert.AreEqual(path.Length, Measure(path, nulTerminated: false, trailing: Encoding.ASCII.GetBytes(trailing), nulSlot: (byte)nulSlot));
        }

        [Test]
        public void NonAsciiPathIsNotTruncated()
        {
            const string path = "/data/local/\u6d4b\u8bd5/lib/arm64/libil2cpp.so";
            Assert.AreEqual(Encoding.UTF8.GetByteCount(path), Measure(path));
        }

        [Test]
        public void NonLibFilenameFallsBackToLastSoBeforeGarbage()
        {
            const string path = "/system/vendor/il2cpp.so";
            Assert.AreEqual(path.Length, Measure(path, nulTerminated: false, trailing: new byte[] { 0x01, 0xFF, 0 }));
        }

        [Test]
        public void ScanIsBounded()
        {
            var path = "/" + new string('a', Il2cppUtils.MAX_LIBRARY_PATH_LENGTH + 100);
            Assert.AreEqual(Il2cppUtils.MAX_LIBRARY_PATH_LENGTH, Measure(path));
        }
    }
}
