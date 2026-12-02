using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace SysPulse.Sensors;

/// <summary>上传 / 下载速率：对所有处于工作状态的物理网卡计数器求和。</summary>
public sealed class NetworkSensor
{
    private long _lastUp;
    private long _lastDown;
    private long _lastTimestamp;
    private bool _primed;

    public double UpBytesPerSec { get; private set; }
    public double DownBytesPerSec { get; private set; }

    private List<NetworkInterface>? _cache;
    private DateTime _cacheTime = DateTime.MinValue;

    private List<NetworkInterface> GetInterfaces()
    {
        if (_cache != null && DateTime.UtcNow - _cacheTime < TimeSpan.FromSeconds(30))
            return _cache;

        var list = new List<NetworkInterface>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (IsEligible(nic))
                    list.Add(nic);
            }
        }
        catch
        {
            // ignore
        }

        _cache = list;
        _cacheTime = DateTime.UtcNow;
        return list;
    }

    public void Read()
    {
        long up = 0, down = 0;
        try
        {
            foreach (var nic in GetInterfaces())
            {
                try
                {
                    var stats = nic.GetIPStatistics();
                    up += stats.BytesSent;
                    down += stats.BytesReceived;
                }
                catch
                {
                    // 网卡刚好被禁用时会抛异常，忽略并重建缓存
                    _cache = null;
                }
            }
        }
        catch
        {
            return;
        }

        long now = Stopwatch.GetTimestamp();
        if (!_primed)
        {
            _lastUp = up;
            _lastDown = down;
            _lastTimestamp = now;
            _primed = true;
            UpBytesPerSec = 0;
            DownBytesPerSec = 0;
            return;
        }

        double seconds = (now - _lastTimestamp) / (double)Stopwatch.Frequency;
        if (seconds <= 0.05)
            return;

        long dUp = up - _lastUp;
        long dDown = down - _lastDown;
        if (dUp < 0) dUp = 0; // 网卡断开重连后计数器会归零
        if (dDown < 0) dDown = 0;

        UpBytesPerSec = dUp / seconds;
        DownBytesPerSec = dDown / seconds;
        _lastUp = up;
        _lastDown = down;
        _lastTimestamp = now;
    }

    private static bool IsEligible(NetworkInterface nic)
    {
        if (nic.OperationalStatus != OperationalStatus.Up)
            return false;
        if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel or NetworkInterfaceType.Unknown)
            return false;

        string name = nic.Name + " " + nic.Description;
        foreach (string bad in ExcludedKeywords)
        {
            if (name.Contains(bad, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        try
        {
            return nic.Supports(NetworkInterfaceComponent.IPv4) || nic.Supports(NetworkInterfaceComponent.IPv6);
        }
        catch
        {
            return true;
        }
    }

    private static readonly string[] ExcludedKeywords =
    {
        "vEthernet", "Loopback", "Bluetooth", "TAP-Windows", "Tunnel", "Pseudo",
        "VMware", "VirtualBox", "Hyper-V", "Npcap", "WireGuard", "Tailscale"
    };
}

