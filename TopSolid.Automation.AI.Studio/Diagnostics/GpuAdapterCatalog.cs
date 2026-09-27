using System.Runtime.InteropServices;

namespace TopSolid.Automation.AI.Studio.Diagnostics;

internal sealed record GpuAdapterDescriptor(
    string Id,
    string Name,
    double? DedicatedCapacityBytes,
    double? SharedCapacityBytes,
    bool IsIntegrated);

/// <summary>Resolves Windows GPU-counter LUIDs to display names and memory capacities.</summary>
internal static class GpuAdapterCatalog
{
    private static readonly Guid Factory1Id = new("C1B6694F-FF09-44A9-B03C-77900A0A1D17");
    private const uint SoftwareAdapterFlag = 2;
    private const int DxgiErrorNotFound = unchecked((int)0x887A0002);

    public static IReadOnlyDictionary<string, GpuAdapterDescriptor> Read()
    {
        IDXGIFactory1? factory = null;
        try
        {
            var factoryId = Factory1Id;
            var result = CreateDXGIFactory1(ref factoryId, out factory);
            if (result < 0) Marshal.ThrowExceptionForHR(result);
            if (factory == null) return new Dictionary<string, GpuAdapterDescriptor>(StringComparer.OrdinalIgnoreCase);

            var adapters = new Dictionary<string, GpuAdapterDescriptor>(StringComparer.OrdinalIgnoreCase);
            for (uint index = 0; index < 32; index++)
            {
                IDXGIAdapter1? adapter = null;
                try
                {
                    result = factory.EnumAdapters1(index, out adapter);
                    if (result == DxgiErrorNotFound) break;
                    if (result < 0) Marshal.ThrowExceptionForHR(result);
                    if (adapter == null) continue;

                    result = adapter.GetDesc1(out var description);
                    if (result < 0 || (description.Flags & SoftwareAdapterFlag) != 0) continue;

                    var id = FormatId(description.AdapterLuid);
                    var dedicated = ToBytes(description.DedicatedVideoMemory);
                    var shared = ToBytes(description.SharedSystemMemory);
                    var name = description.Description?.Trim();
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    if (description.VendorId == 0 || name.Contains("Remote Display", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Basic Render Driver", StringComparison.OrdinalIgnoreCase)) continue;

                    // Intel display adapters on hybrid laptops are integrated even when the driver reserves
                    // a small amount of local memory. Capacity sorting still favors a larger discrete GPU.
                    var integrated = description.VendorId == 0x8086 || dedicated == 0;
                    adapters[id] = new GpuAdapterDescriptor(id, name,
                        dedicated > 0 ? dedicated : null, shared > 0 ? shared : null, integrated);
                }
                finally
                {
                    if (adapter != null) Marshal.ReleaseComObject(adapter);
                }
            }
            return adapters;
        }
        catch (Exception error) when (error is COMException or DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            // GPU counters remain useful even if optional DXGI name/capacity discovery is unavailable.
            return new Dictionary<string, GpuAdapterDescriptor>(StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            if (factory != null) Marshal.ReleaseComObject(factory);
        }
    }

    private static string FormatId(AdapterLuid luid) =>
        $"luid_0x{unchecked((uint)luid.HighPart):x8}_0x{luid.LowPart:x8}_phys_0";

    private static double ToBytes(UIntPtr value) => value.ToUInt64();

    [DllImport("dxgi.dll", ExactSpelling = true)]
    private static extern int CreateDXGIFactory1(ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IDXGIFactory1 factory);

    [ComImport, Guid("C1B6694F-FF09-44A9-B03C-77900A0A1D17"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIFactory1
    {
        [PreserveSig] int SetPrivateData(ref Guid name, uint dataSize, IntPtr data);
        [PreserveSig] int SetPrivateDataInterface(ref Guid name, IntPtr unknown);
        [PreserveSig] int GetPrivateData(ref Guid name, ref uint dataSize, IntPtr data);
        [PreserveSig] int GetParent(ref Guid riid, out IntPtr parent);
        [PreserveSig] int EnumAdapters(uint index, out IntPtr adapter);
        [PreserveSig] int MakeWindowAssociation(IntPtr window, uint flags);
        [PreserveSig] int GetWindowAssociation(out IntPtr window);
        [PreserveSig] int CreateSwapChain(IntPtr device, IntPtr description, out IntPtr swapChain);
        [PreserveSig] int CreateSoftwareAdapter(IntPtr module, out IntPtr adapter);
        [PreserveSig] int EnumAdapters1(uint index, [MarshalAs(UnmanagedType.Interface)] out IDXGIAdapter1 adapter);
        [PreserveSig] int IsCurrent();
    }

    [ComImport, Guid("29038f61-3839-4626-91fd-086879011a05"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIAdapter1
    {
        [PreserveSig] int SetPrivateData(ref Guid name, uint dataSize, IntPtr data);
        [PreserveSig] int SetPrivateDataInterface(ref Guid name, IntPtr unknown);
        [PreserveSig] int GetPrivateData(ref Guid name, ref uint dataSize, IntPtr data);
        [PreserveSig] int GetParent(ref Guid riid, out IntPtr parent);
        [PreserveSig] int EnumOutputs(uint index, out IntPtr output);
        [PreserveSig] int GetDesc(out IntPtr description);
        [PreserveSig] int CheckInterfaceSupport(ref Guid interfaceName, out long userModeVersion);
        [PreserveSig] int GetDesc1(out DxgiAdapterDescription1 description);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DxgiAdapterDescription1
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public uint VendorId;
        public uint DeviceId;
        public uint SubSystemId;
        public uint Revision;
        public UIntPtr DedicatedVideoMemory;
        public UIntPtr DedicatedSystemMemory;
        public UIntPtr SharedSystemMemory;
        public AdapterLuid AdapterLuid;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AdapterLuid
    {
        public uint LowPart;
        public int HighPart;
    }
}
