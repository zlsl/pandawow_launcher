using System.Runtime.InteropServices;
using PandaWOW.Launcher.Diagnostics;

namespace PandaWOW.Launcher.Services;

public static class VulkanAvailability
{
    private const uint VkStructureTypeInstanceCreateInfo = 1;
    private const int VkSuccess = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct VkInstanceCreateInfo
    {
        public uint StructureType;
        public IntPtr Next;
        public uint Flags;
        public IntPtr ApplicationInfo;
        public uint EnabledLayerCount;
        public IntPtr EnabledLayerNames;
        public uint EnabledExtensionCount;
        public IntPtr EnabledExtensionNames;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int VkEnumerateInstanceVersion(out uint apiVersion);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int VkCreateInstance(
        ref VkInstanceCreateInfo createInfo,
        IntPtr allocator,
        out IntPtr instance);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int VkEnumeratePhysicalDevices(
        IntPtr instance,
        ref uint physicalDeviceCount,
        IntPtr physicalDevices);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void VkDestroyInstance(
        IntPtr instance,
        IntPtr allocator);

    public static VulkanAvailabilityResult Check()
    {
        var loaderNames = OperatingSystem.IsWindows()
            ? new[] { "vulkan-1.dll" }
            : OperatingSystem.IsLinux()
                ? new[] { "libvulkan.so.1", "libvulkan.so" }
                : [];
        if (loaderNames.Length == 0)
        {
            return new(false, null, null, false, 0, "Unsupported operating system.");
        }

        IntPtr library = IntPtr.Zero;
        string? loaderName = null;
        foreach (var candidate in loaderNames)
        {
            if (!NativeLibrary.TryLoad(candidate, out library))
            {
                continue;
            }

            loaderName = candidate;
            break;
        }

        if (library == IntPtr.Zero)
        {
            return new(false, null, null, false, 0, "Vulkan loader was not found.");
        }

        try
        {
            var apiVersion = GetApiVersion(library);
            if (!TryGetDelegate<VkCreateInstance>(
                    library,
                    "vkCreateInstance",
                    out var createInstance)
                || !TryGetDelegate<VkEnumeratePhysicalDevices>(
                    library,
                    "vkEnumeratePhysicalDevices",
                    out var enumeratePhysicalDevices)
                || !TryGetDelegate<VkDestroyInstance>(
                    library,
                    "vkDestroyInstance",
                    out var destroyInstance))
            {
                return new(
                    true,
                    loaderName,
                    apiVersion,
                    false,
                    0,
                    "Required Vulkan functions were not exported by the loader.");
            }

            var createInfo = new VkInstanceCreateInfo
            {
                StructureType = VkStructureTypeInstanceCreateInfo
            };
            var createResult = createInstance(
                ref createInfo,
                IntPtr.Zero,
                out var instance);
            if (createResult != VkSuccess || instance == IntPtr.Zero)
            {
                return new(
                    true,
                    loaderName,
                    apiVersion,
                    false,
                    0,
                    $"vkCreateInstance failed with VkResult {createResult}.");
            }

            try
            {
                uint deviceCount = 0;
                var enumerateResult = enumeratePhysicalDevices(
                    instance,
                    ref deviceCount,
                    IntPtr.Zero);
                return enumerateResult == VkSuccess
                    ? new(
                        true,
                        loaderName,
                        apiVersion,
                        true,
                        deviceCount,
                        deviceCount > 0
                            ? null
                            : "No Vulkan physical devices were found.")
                    : new(
                        true,
                        loaderName,
                        apiVersion,
                        true,
                        0,
                        $"vkEnumeratePhysicalDevices failed with VkResult "
                        + $"{enumerateResult}.");
            }
            finally
            {
                destroyInstance(instance, IntPtr.Zero);
            }
        }
        catch (Exception error)
        {
            LauncherLog.Error(
                "Vulkan",
                "Vulkan availability check failed.",
                error);
            return new(
                true,
                loaderName,
                null,
                false,
                0,
                LauncherLog.FormatReasonChain(error));
        }
        finally
        {
            NativeLibrary.Free(library);
        }
    }

    private static Version GetApiVersion(IntPtr library)
    {
        if (!TryGetDelegate<VkEnumerateInstanceVersion>(
                library,
                "vkEnumerateInstanceVersion",
                out var enumerateVersion)
            || enumerateVersion(out var packedVersion) != VkSuccess)
        {
            return new Version(1, 0, 0);
        }

        return new Version(
            (int)((packedVersion >> 22) & 0x7F),
            (int)((packedVersion >> 12) & 0x3FF),
            (int)(packedVersion & 0xFFF));
    }

    private static bool TryGetDelegate<T>(
        IntPtr library,
        string name,
        out T function)
        where T : Delegate
    {
        if (NativeLibrary.TryGetExport(library, name, out var address))
        {
            function = Marshal.GetDelegateForFunctionPointer<T>(address);
            return true;
        }

        function = null!;
        return false;
    }
}

public sealed record VulkanAvailabilityResult(
    bool LoaderFound,
    string? LoaderName,
    Version? ApiVersion,
    bool InstanceCreated,
    uint PhysicalDeviceCount,
    string? Error)
{
    public bool IsAvailable =>
        LoaderFound && InstanceCreated && PhysicalDeviceCount > 0;
}
