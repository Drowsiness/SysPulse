using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SysPulse.Sensors;

/// <summary>
/// 直接向物理磁盘要温度，避开 LibreHardwareMonitor 每次重新枚举磁盘的高开销。
/// 两条路径：
///   1) StorageDeviceTemperatureProperty（22）——部分 NVMe/SATA 驱动支持，最简单；
///   2) NVMe SMART / Health Log（协议相关查询 20）——绝大多数 NVMe 走这条，温度在日志第 2-3 字节（开尔文）。
/// 都失败时返回空，由上层决定是否退回 LHM。
/// </summary>
internal sealed class DiskTemperatureSensor
{
    private const uint IoctlStorageQueryProperty = 0x002D1400;

    private const uint StorageDeviceTemperatureProperty = 22;
    private const uint StorageDeviceProperty = 0;
    private const uint StorageDeviceProtocolSpecificProperty = 20;
    private const uint ProtocolSpecificProperty = 2;   // STORAGE_QUERY_TYPE
    private const uint ProtocolTypeNvme = 3;           // STORAGE_PROTOCOL_TYPE
    private const uint NvmeDataTypeLogPage = 2;        // STORAGE_PROTOCOL_NVME_DATA_TYPE
    private const uint NvmeSmartHealthLogPage = 0x02;

    public sealed record DiskInfo(string Name, double Celsius);

    public string LastDiagnostics { get; private set; } = "";

    private List<DiskInfo> _cache = new();
    private DateTime _cacheTime = DateTime.MinValue;
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(20);

    public IReadOnlyList<DiskInfo> Read(bool force = false)
    {
        if (!force && DateTime.UtcNow - _cacheTime < CacheDuration)
            return _cache;

        var result = new List<DiskInfo>();
        var diag = new System.Text.StringBuilder();

        for (int index = 0; index < 8; index++)
        {
            string path = @"\\.\PhysicalDrive" + index;
            using SafeFileHandle? handle = Open(path, out int openError);
            if (handle == null)
            {
                if (index < 4)
                    diag.Append($"{path}: open err={openError}; ");
                continue;
            }

            double? celsius = QueryTemperatureProperty(handle, out string detail1);
            string via = "temp-prop";
            if (celsius == null)
            {
                celsius = QueryNvmeSmart(handle, out string detail2);
                via = "nvme-smart";
                detail1 = detail1 + " / " + detail2;
            }

            if (celsius is { } t && t > 0 && t < 130)
            {
                string name = QueryModel(handle) ?? $"磁盘 {index}";
                result.Add(new DiskInfo(name, t));
                diag.Append($"{path}: {t}°C via {via}; ");
            }
            else
            {
                diag.Append($"{path}: 失败 {detail1}; ");
            }
        }

        _cache = result;
        _cacheTime = DateTime.UtcNow;
        LastDiagnostics = diag.ToString();
        return result;
    }

    private static SafeFileHandle? Open(string path, out int error)
    {
        // GENERIC_READ：只有带读权限打开，IOCTL_STORAGE_QUERY_PROPERTY 才会被接受（需要管理员）
        var handle = CreateFileW(path, 0x80000000, 3 /*FILE_SHARE_READ|WRITE*/, IntPtr.Zero, 3 /*OPEN_EXISTING*/, 0, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            error = Marshal.GetLastWin32Error();
            handle.Dispose();
            return null;
        }

        error = 0;
        return handle;
    }

    /// <summary>路径 1：直接查 StorageDeviceTemperatureProperty。</summary>
    private static double? QueryTemperatureProperty(SafeFileHandle handle, out string detail)
    {
        detail = "";
        try
        {
            byte[] input = BuildQuery(StorageDeviceTemperatureProperty, 0);
            IntPtr buffer = Marshal.AllocHGlobal(1024);
            try
            {
                bool ok = DeviceIoControl(handle, IoctlStorageQueryProperty, input, (uint)input.Length,
                    buffer, 1024, out uint returned, IntPtr.Zero);
                if (!ok)
                {
                    detail = $"temp-prop err={Marshal.GetLastWin32Error()}";
                    return null;
                }

                if (returned < 20)
                {
                    detail = $"temp-prop returned={returned}";
                    return null;
                }

                int infoCount = Marshal.ReadInt16(buffer, 12);
                if (infoCount <= 0)
                {
                    detail = "temp-prop infoCount=0";
                    return null;
                }

                short raw = Marshal.ReadInt16(buffer, 16 + 2); // Info[0].Temperature
                detail = $"temp-prop={raw}";
                return raw;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch (Exception ex)
        {
            detail = "temp-prop ex=" + ex.Message;
            return null;
        }
    }

    /// <summary>路径 2：NVMe SMART / Health Information（Log Page 0x02）。</summary>
    private static double? QueryNvmeSmart(SafeFileHandle handle, out string detail)
    {
        detail = "";
        try
        {
            // STORAGE_PROPERTY_QUERY 的 AdditionalParameters 从偏移 8 开始（两个 ULONG 之后）
            const int queryHeader = 8;
            const int protocolSize = 40;   // STORAGE_PROTOCOL_SPECIFIC_QUERY
            byte[] input = new byte[52];   // queryHeader + protocolSize + 4（对齐填充）

            BitConverter.GetBytes(StorageDeviceProtocolSpecificProperty).CopyTo(input, 0);
            BitConverter.GetBytes(ProtocolSpecificProperty).CopyTo(input, 4);

            int p = queryHeader;
            BitConverter.GetBytes(ProtocolTypeNvme).CopyTo(input, p);          // ProtocolType
            BitConverter.GetBytes(NvmeDataTypeLogPage).CopyTo(input, p + 4);   // DataType
            BitConverter.GetBytes(NvmeSmartHealthLogPage).CopyTo(input, p + 8);// Log page 0x02
            BitConverter.GetBytes(0u).CopyTo(input, p + 12);                   // SubValue
            BitConverter.GetBytes((uint)protocolSize).CopyTo(input, p + 16);   // ProtocolDataOffset
            BitConverter.GetBytes(512u).CopyTo(input, p + 20);                 // ProtocolDataLength

            IntPtr buffer = Marshal.AllocHGlobal(4096);
            try
            {
                bool ok = DeviceIoControl(handle, IoctlStorageQueryProperty, input, (uint)input.Length,
                    buffer, 4096, out uint returned, IntPtr.Zero);
                if (!ok)
                {
                    detail = $"nvme err={Marshal.GetLastWin32Error()}";
                    return null;
                }

                if (returned < 48)
                {
                    detail = $"nvme returned={returned}";
                    return null;
                }

                // STORAGE_PROTOCOL_DATA_DESCRIPTOR: Version(0) Size(4) ProtocolSpecificData(8…)
                // ProtocolSpecificData.ProtocolDataOffset 位于 8+16
                int dataOffset = Marshal.ReadInt32(buffer, 8 + 16);
                int logOffset = 8 + dataOffset;
                if (dataOffset <= 0 || logOffset + 3 >= returned)
                {
                    detail = $"nvme offset={dataOffset} returned={returned}";
                    return null;
                }

                int kelvin = (byte)Marshal.ReadByte(buffer, logOffset + 1)
                             | ((byte)Marshal.ReadByte(buffer, logOffset + 2) << 8);
                if (kelvin < 200 || kelvin > 400)
                {
                    detail = $"nvme kelvin={kelvin}";
                    return null;
                }

                detail = $"nvme={kelvin}K";
                return Math.Round(kelvin - 273.15, 1);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch (Exception ex)
        {
            detail = "nvme ex=" + ex.Message;
            return null;
        }
    }

    private static byte[] BuildQuery(uint propertyId, uint queryType)
    {
        byte[] input = new byte[12];
        BitConverter.GetBytes(propertyId).CopyTo(input, 0);
        BitConverter.GetBytes(queryType).CopyTo(input, 4);
        return input;
    }

    private static string? QueryModel(SafeFileHandle handle)
    {
        try
        {
            byte[] input = BuildQuery(StorageDeviceProperty, 0);
            IntPtr buffer = Marshal.AllocHGlobal(1024);
            try
            {
                if (!DeviceIoControl(handle, IoctlStorageQueryProperty, input, (uint)input.Length,
                        buffer, 1024, out uint returned, IntPtr.Zero)
                    || returned < 32)
                {
                    return null;
                }

                // STORAGE_DEVICE_DESCRIPTOR: 12 = VendorIdOffset, 16 = ProductIdOffset
                int vendorOffset = Marshal.ReadInt32(buffer, 12);
                int productOffset = Marshal.ReadInt32(buffer, 16);
                string vendor = vendorOffset > 0 ? Marshal.PtrToStringAnsi(buffer + vendorOffset)?.Trim() ?? "" : "";
                string product = productOffset > 0 ? Marshal.PtrToStringAnsi(buffer + productOffset)?.Trim() ?? "" : "";
                string name = (vendor + " " + product).Trim();
                return name.Length > 0 ? name : null;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch
        {
            return null;
        }
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFileW(string fileName, uint desiredAccess, uint shareMode,
        IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint ioControlCode,
        [In] byte[] inBuffer, uint inBufferSize, IntPtr outBuffer, uint outBufferSize,
        out uint bytesReturned, IntPtr overlapped);
}

