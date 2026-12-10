using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace TrayScanStandard.Apis.Plc;

public sealed record WcsNetworkRoute(IPAddress LocalAddress, IPAddress Mask, int InterfaceIndex, string InterfaceName);

public interface IWcsNetworkRouteResolver
{
    WcsNetworkRoute Resolve(PlcSettings settings);
}

public sealed record WcsLanAddress(string Name, int InterfaceIndex, IPAddress Address, IPAddress Mask,
    bool IsUp, bool IsEthernet, bool IsVirtual, bool IsPreferred);

/// <summary>Production WCS traffic must use an active wired IPv4 LAN, never a TUN/default proxy route.</summary>
public sealed class WcsNetworkRouteResolver : IWcsNetworkRouteResolver
{
    public WcsNetworkRoute Resolve(PlcSettings settings) => Select(settings, ReadAddresses());

    public static WcsNetworkRoute Select(PlcSettings settings, IEnumerable<WcsLanAddress> addresses)
    {
        var target = settings.GetWcsEndpoint().Address;
        var all = addresses.ToArray();
        if (!IsUnicast(target) || all.Any(item => item.Address.Equals(target)))
            throw new IOException($"WCS目标{target}必须是另一台服务器的IPv4地址，不能是本机、回环或广播地址。");
        var candidates = all.Where(item => item.IsUp && item.IsEthernet && !item.IsVirtual && item.IsPreferred &&
            item.InterfaceIndex > 0 && IsUnicast(item.Address) && SameSubnet(item.Address, target, item.Mask)).ToArray();
        if (!string.IsNullOrWhiteSpace(settings.LocalIp))
        {
            var local = IPAddress.Parse(settings.LocalIp);
            candidates = candidates.Where(item => item.Address.Equals(local)).ToArray();
        }
        if (candidates.Length == 0)
            throw new IOException($"连接WCS {settings.WcsEndpoint}失败：没有已插网线且与目标同网段的有效有线IPv4地址。请检查网线、本机业务IP/掩码及本地设备IP；虚拟网卡和WLAN不计为该业务连接。");
        if (candidates.Select(item => item.InterfaceIndex).Distinct().Count() > 1)
            throw new IOException("有多张同网段有线网卡，请在本地设备IP中明确指定业务网卡地址。");
        var selected = candidates.OrderByDescending(item => PrefixBits(item.Mask)).ThenBy(item => item.Address.ToString()).First();
        return new WcsNetworkRoute(selected.Address, selected.Mask, selected.InterfaceIndex, selected.Name);
    }

    public static bool SameSubnet(IPAddress local, IPAddress target, IPAddress mask)
    {
        if (local.AddressFamily != AddressFamily.InterNetwork || target.AddressFamily != AddressFamily.InterNetwork ||
            mask.AddressFamily != AddressFamily.InterNetwork || mask.Equals(IPAddress.Any)) return false;
        var source = local.GetAddressBytes(); var destination = target.GetAddressBytes(); var bits = mask.GetAddressBytes();
        return Enumerable.Range(0, 4).All(index => (source[index] & bits[index]) == (destination[index] & bits[index]));
    }

    private static bool IsUnicast(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(address)) return false;
        var bytes = address.GetAddressBytes();
        return bytes[0] is > 0 and < 224 && !(bytes[0] == 169 && bytes[1] == 254) && !address.Equals(IPAddress.Broadcast);
    }
    private static int PrefixBits(IPAddress mask) => mask.GetAddressBytes().Sum(value => System.Numerics.BitOperations.PopCount((uint)value));

    private static IEnumerable<WcsLanAddress> ReadAddresses()
    {
        string[] virtualHints = ["virtual", "vmware", "hyper-v", "wintun", "tunnel", "wireguard", "tailscale", "zerotier", "clash", "tap-windows", "vpn"];
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            IPv4InterfaceProperties? ipv4;
            UnicastIPAddressInformation[] unicast;
            try
            {
                if (!adapter.Supports(NetworkInterfaceComponent.IPv4)) continue;
                var properties = adapter.GetIPProperties();
                ipv4 = properties.GetIPv4Properties();
                unicast = properties.UnicastAddresses.ToArray();
            }
            catch (NetworkInformationException) { continue; }
            var description = adapter.Name + " " + adapter.Description;
            var ethernet = adapter.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or
                NetworkInterfaceType.FastEthernetFx or NetworkInterfaceType.FastEthernetT;
            var isVirtual = adapter.NetworkInterfaceType is NetworkInterfaceType.Tunnel or NetworkInterfaceType.Loopback ||
                adapter.Name.Equals("Meta", StringComparison.OrdinalIgnoreCase) ||
                virtualHints.Any(hint => description.Contains(hint, StringComparison.OrdinalIgnoreCase));
            foreach (var address in unicast.Where(item => item.Address.AddressFamily == AddressFamily.InterNetwork))
                yield return new WcsLanAddress(adapter.Name, ipv4?.Index ?? 0, address.Address, address.IPv4Mask,
                    adapter.OperationalStatus == OperationalStatus.Up, ethernet, isVirtual,
                    address.DuplicateAddressDetectionState == DuplicateAddressDetectionState.Preferred);
        }
    }
}
