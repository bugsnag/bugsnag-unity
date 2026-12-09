using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using AOT;
using BugsnagUnity.Payload;

namespace BugsnagUnity
{
    internal class Il2cppUtils
    {

#if UNITY_ANDROID
        private const int IL2CPP_BUILD_ID_MAX_LENGTH = 40;
#endif

#if ENABLE_IL2CPP && UNITY_2023_1_OR_NEWER

        [DllImport("__Internal")]
        private static extern IntPtr il2cpp_gchandle_get_target(IntPtr gchandle);
        private static IntPtr GHandle_Get_Target(IntPtr gchandle) => il2cpp_gchandle_get_target(gchandle);

#elif ENABLE_IL2CPP && UNITY_2021_3_OR_NEWER

        [DllImport("__Internal")]
        private static extern IntPtr il2cpp_gchandle_get_target(int gchandle);
        private static IntPtr GHandle_Get_Target(IntPtr gchandle) => il2cpp_gchandle_get_target(gchandle.ToInt32());

#endif

#if ENABLE_IL2CPP && UNITY_2021_3_OR_NEWER

        [DllImport("__Internal")]
        private static extern void il2cpp_free(IntPtr ptr);

        [DllImport("__Internal")]
        private static extern void il2cpp_native_stack_trace(IntPtr exc, out IntPtr addresses, out int numFrames, out IntPtr imageUUID, out IntPtr imageName);

        private static void NativeStackTrace(IntPtr exc, out IntPtr addresses, out int numFrames, out IntPtr imageUUID, out IntPtr imageName) =>
            il2cpp_native_stack_trace(exc, out addresses, out numFrames, out imageUUID, out imageName);

        private static void Free(IntPtr ptr) => il2cpp_free(ptr);

#else

        private static void Free(IntPtr ptr) { }

#endif

#nullable enable
        private static string? ExtractString(IntPtr pString, Int32 iLimit)
        {
            return (pString == IntPtr.Zero) ? null : Marshal.PtrToStringAnsi(pString, iLimit);
        }

        private static string? ExtractString(IntPtr pString)
        {
            return (pString == IntPtr.Zero) ? null : Marshal.PtrToStringAnsi(pString);
        }

        internal const int MAX_LIBRARY_PATH_LENGTH = 4096;

        // Finds the end of a path that may lack a NUL (IL2CPP off-by-one). As before, the path ends at NUL or at
        // the first ".so", except inside an Android app install directory (".../app/<package>/lib/<abi>/"):
        // there a ".so" before the "lib" directory belongs to the package name (e.g. "com.so.myapp") and is
        // skipped, since a "lib" directory always follows within the string. Control bytes end the path.
        // Assumes IL2CPP allocates strlen + 1 bytes, so peeking one byte past ".so" reads the NUL slot.
        internal static Int32 FindStringTerminator(IntPtr pString, string terminator)
        {
            if (pString == IntPtr.Zero || string.IsNullOrEmpty(terminator))
            {
                return 0;
            }

            var first = terminator[0];
            var length = terminator.Length;
            var matched = 0;
            var componentStart = 0;
            var inAppDir = false;
            var inLibDir = false;
            var candidate = -1;
            for (var i = 0; i < MAX_LIBRARY_PATH_LENGTH; i++)
            {
                var b = Marshal.ReadByte(pString, i);

                if (matched > 0 && b == terminator[matched])
                {
                    matched++;
                }
                else if (b == first)
                {
                    matched = 1;
                }
                else
                {
                    matched = 0;
                    if (b == '/')
                    {
                        if (i - componentStart == 3)
                        {
                            var c0 = Marshal.ReadByte(pString, componentStart);
                            var c1 = Marshal.ReadByte(pString, componentStart + 1);
                            var c2 = Marshal.ReadByte(pString, componentStart + 2);
                            if (c0 == 'l' && c1 == 'i' && c2 == 'b')
                            {
                                inLibDir = true;
                            }
                            else if (c0 == 'a' && c1 == 'p' && c2 == 'p')
                            {
                                inAppDir = true;
                            }
                        }
                        componentStart = i + 1;
                        candidate = -1;
                    }
                    // NUL or control byte: end of the string
                    else if (b < 0x20 || b == 0x7F)
                    {
                        return candidate >= 0 ? candidate : i;
                    }
                    continue;
                }

                if (matched < length)
                {
                    continue;
                }

                matched = 0;
                var end = i + 1;
                if (inLibDir || !inAppDir || end >= MAX_LIBRARY_PATH_LENGTH)
                {
                    return end;
                }
                var next = Marshal.ReadByte(pString, end);
                if (next == 0)
                {
                    return end;
                }
                if (next != '/')
                {
                    candidate = end;
                }
            }

            return candidate >= 0 ? candidate : MAX_LIBRARY_PATH_LENGTH;
        }

        internal static StackTraceLine[] ToStackFrames(System.Exception exception, Func<System.Exception, IntPtr[], String, String, StackTraceLine[]> stackTransformer)
        {
            var notFound = new StackTraceLine[0];
            if (exception == null)
            {
                return notFound;
            }

#if ENABLE_IL2CPP && UNITY_2021_3_OR_NEWER
             var hException = GCHandle.Alloc(exception);
             var pNativeAddresses = IntPtr.Zero;
             var pImageUuid = IntPtr.Zero;
             var pImageName = IntPtr.Zero;
             try
             {
                 if (hException == null)
                 {
                     return notFound;
                 }

                 var pException = Il2cppUtils.GHandle_Get_Target(GCHandle.ToIntPtr(hException));

                 if (pException == IntPtr.Zero)
                 {
                     return notFound;
                 }

                 var frameCount = 0;
                 string? mainImageFileName = null;
                 string? mainImageUuid = null;

                 NativeStackTrace(pException, out pNativeAddresses, out frameCount, out pImageUuid, out pImageName);
                 if (pNativeAddresses == IntPtr.Zero)
                 {
                     return notFound;
                 }

#if UNITY_ANDROID

                 // Marshal.PtrToStringAnsi without a limit is unsafe due to an off-by-one error where `strncpy` is
                 // incorrectly given `strlen` instead of `strlen + 1`, so we look for the ".so" that ends the library
                 // filename as a terminator, skipping one in the app's package name (or NULL whichever comes first)
                 var iMainImageFileNameLimit = Il2cppUtils.FindStringTerminator(pImageName, ".so");
                 mainImageFileName = Il2cppUtils.ExtractString(pImageName, iMainImageFileNameLimit);
                 mainImageUuid = Il2cppUtils.ExtractString(pImageUuid, IL2CPP_BUILD_ID_MAX_LENGTH);

#else

                 mainImageFileName = Il2cppUtils.ExtractString(pImageName);
                 mainImageUuid = Il2cppUtils.ExtractString(pImageUuid);

#endif

                 var nativeAddresses = new IntPtr[frameCount];
                 Marshal.Copy(pNativeAddresses, nativeAddresses, 0, frameCount);

                 return stackTransformer(exception, nativeAddresses, mainImageFileName, mainImageUuid);
             }
             finally
             {
                 if (pImageUuid != IntPtr.Zero)
                 {
                     Il2cppUtils.Free(pImageUuid);
                 }
                 if (pImageName != IntPtr.Zero)
                 {
                     Il2cppUtils.Free(pImageName);
                 }
                 if (pNativeAddresses != IntPtr.Zero)
                 {
                     Il2cppUtils.Free(pNativeAddresses);
                 }
                 if (hException != null)
                 {
                     hException.Free();
                 }
             }
#else
            return notFound;
#endif
        }
    }
}
