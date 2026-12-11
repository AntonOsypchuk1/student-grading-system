using System.Runtime.InteropServices;
using TesseractOCR;
using TesseractOCR.InteropDotNet;

namespace SGS.DocumentProcessing.Services.Processing;

internal static class TesseractNativeLibraries
{
    private static readonly object NativeConfigurationLock = new();
    private static bool LinuxConfigured;
    private static string? NativeDirectory;

    public static void Configure(string? nativeLibraryDirectory)
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        lock (NativeConfigurationLock)
        {
            string directory = string.IsNullOrWhiteSpace(nativeLibraryDirectory)
                ? AppContext.BaseDirectory
                : Path.GetFullPath(nativeLibraryDirectory, AppContext.BaseDirectory);
            if (LinuxConfigured)
            {
                if (NativeDirectory != directory)
                {
                    throw new InvalidOperationException("The native library path is process-wide.");
                }

                return;
            }
            // The wrapper expects versioned aliases under the architecture directory.
            LibraryLoader.Instance.CustomSearchPath = directory;
            NativeLibrary.SetDllImportResolver(typeof(Engine).Assembly, (name, assembly, searchPath) =>
                name == "libdl" && NativeLibrary.TryLoad("libdl.so.2", assembly, searchPath, out IntPtr handle)
                    ? handle : IntPtr.Zero);
            NativeDirectory = directory;
            LinuxConfigured = true;
        }
    }
}
