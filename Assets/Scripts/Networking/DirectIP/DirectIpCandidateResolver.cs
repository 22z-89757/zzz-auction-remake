using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using UnityEngine;

namespace AuctionRemake.Networking
{
    /// <summary>表示候选 IPv4 的联机推荐优先级分组，数值越小排位越靠前。</summary>
    public enum DirectIpCandidateCategory
    {
        /// <summary>虚拟局域网组网工具地址（如 ZeroTier、Radmin、Tailscale、蒲公英等）。</summary>
        VirtualLan = 0,

        /// <summary>本机真实局域网物理网卡地址（具备默认网关的 Wi-Fi 或有线以太网）。</summary>
        LocalLan = 1,

        /// <summary>热点或其余无默认网关的普通私网地址。</summary>
        Other = 2,

        /// <summary>代理 TUN、本机虚拟机/容器网桥或链路本地地址，排在列表末尾。</summary>
        LowPriority = 3
    }

    /// <summary>表示一条可供直连客户端尝试的本机 IPv4 候选地址、网卡名及推荐分组。</summary>
    public readonly struct DirectIpCandidate : IEquatable<DirectIpCandidate>
    {
        /// <summary>获取候选的 IPv4 地址文本。</summary>
        public string Address { get; }

        /// <summary>获取对应网卡的显示名称，无网卡信息时为空字符串。</summary>
        public string AdapterName { get; }

        /// <summary>获取用于排序的推荐优先级分组。</summary>
        public DirectIpCandidateCategory Category { get; }

        /// <summary>获取界面展示用的简短分组标签（如「组网」「局域网」「代理」）。</summary>
        public string CategoryTag { get; }

        /// <summary>构造一条包含地址、网卡名称、优先级分组与标签的候选条目。</summary>
        public DirectIpCandidate(
            string address,
            string adapterName = "",
            DirectIpCandidateCategory category = DirectIpCandidateCategory.Other,
            string categoryTag = "")
        {
            Address = address?.Trim() ?? string.Empty;
            AdapterName = adapterName?.Trim() ?? string.Empty;
            Category = category;
            CategoryTag = categoryTag?.Trim() ?? string.Empty;
        }

        /// <summary>拼装为客户端可直接粘贴的「IP:端口」端点文本。</summary>
        public string FormatEndpoint(int port) => $"{Address}:{port}";

        /// <summary>判断两条候选记录是否具有相同的地址、网卡名称和分组。</summary>
        public bool Equals(DirectIpCandidate other)
        {
            return string.Equals(Address, other.Address, StringComparison.Ordinal)
                && string.Equals(AdapterName, other.AdapterName, StringComparison.Ordinal)
                && Category == other.Category
                && string.Equals(CategoryTag, other.CategoryTag, StringComparison.Ordinal);
        }

        /// <summary>重写对象相等比较，便于测试集合断言。</summary>
        public override bool Equals(object obj) => obj is DirectIpCandidate other && Equals(other);

        /// <summary>结合地址、网卡名称与分组生成哈希码。</summary>
        public override int GetHashCode() => HashCode.Combine(Address, AdapterName, Category, CategoryTag);
    }

    /// <summary>枚举、分类并按联机可能性排序房主全网卡监听时可复制的本机 IPv4 候选列表。</summary>
    public static class DirectIpCandidateResolver
    {
        /// <summary>监听本机所有 IPv4 网卡的默认通配地址。</summary>
        public const string AnyListenAddress = "0.0.0.0";

        /// <summary>无可用外部网卡时兜底使用的本机回环地址。</summary>
        public const string LoopbackAddress = "127.0.0.1";

        /// <summary>客户端省略端口时使用的默认 UDP 端口。</summary>
        public const int DefaultPort = 7777;

        private static readonly string[] VirtualLanKeywords =
        {
            "zerotier", "radmin", "tailscale", "easytier", "hamachi",
            "oray", "pgy", "蒲公英", "节点小宝", "wireguard", "openvpn",
            "nebula", "tinc", "n2n", "netbird", "headscale", "vnt", "lan-play"
        };

        private static readonly string[] ProxyKeywords =
        {
            "clash", "mihomo", "sing-box", "singbox", "v2ray", "xray",
            "nekobox", "shadowsocks", "flclash", "hiddify", "surge"
        };

        private static readonly string[] LocalVmKeywords =
        {
            "wsl", "hyper-v", "vethernet", "vmware", "virtualbox",
            "vbox", "docker", "loopback", "npcap", "km-test"
        };

        private static readonly string[] HotspotKeywords =
        {
            "wi-fi direct", "hosted network", "mobile hotspot"
        };

        private static readonly string[] NonPhysicalLanKeywords =
        {
            "virtual", "tunnel", "tap", "tun", "bluetooth", "蓝牙", "vpn"
        };

        /// <summary>判断给定地址是否为全网卡监听地址 0.0.0.0。</summary>
        public static bool IsAnyListenAddress(string address)
        {
            string trimmed = address?.Trim();
            return !string.IsNullOrEmpty(trimmed)
                && IPAddress.TryParse(trimmed, out IPAddress parsed)
                && parsed.AddressFamily == AddressFamily.InterNetwork
                && parsed.Equals(IPAddress.Any);
        }

        /// <summary>解析单输入框中的「IP」或「IP:端口」（兼容前后空格与中文冒号），省略端口时回落到默认端口。</summary>
        public static bool TryParseEndpoint(
            string input,
            int defaultPort,
            out string address,
            out int port,
            out string error)
        {
            address = string.Empty;
            port = defaultPort;
            error = null;

            string normalized = (input ?? string.Empty).Trim().Replace('：', ':');
            if (string.IsNullOrEmpty(normalized))
            {
                error = "请输入房间地址（例如 192.168.1.10:7777）。";
                return false;
            }

            string[] parts = normalized.Split(':');
            if (parts.Length > 2)
            {
                error = "地址格式不正确，请输入 IP 或 IP:端口。";
                return false;
            }

            address = parts[0].Trim();
            if (string.IsNullOrEmpty(address))
            {
                error = "请输入有效的 IPv4 地址。客户端需要填写服务器的实际地址。";
                return false;
            }

            if (parts.Length == 2)
            {
                string portText = parts[1].Trim();
                if (!int.TryParse(portText, out port) || port is < 1 or > ushort.MaxValue)
                {
                    error = "UDP 端口必须在 1 至 65535 之间。";
                    return false;
                }
            }
            else if (port is < 1 or > ushort.MaxValue)
            {
                port = DefaultPort;
            }

            return true;
        }

        /// <summary>按网卡特征与 IP 段判定候选分组与展示标签；仅用于排序与提示，不丢弃地址。</summary>
        public static (DirectIpCandidateCategory Category, string Tag) Classify(
            string address,
            string adapterName,
            string adapterDescription,
            NetworkInterfaceType interfaceType,
            bool hasIpv4Gateway)
        {
            byte[] bytes = IPAddress.TryParse(address?.Trim(), out IPAddress parsed)
                && parsed.AddressFamily == AddressFamily.InterNetwork
                ? parsed.GetAddressBytes()
                : null;

            string name = adapterName?.Trim() ?? string.Empty;
            string description = adapterDescription?.Trim() ?? string.Empty;
            string combined = $"{name} {description}";

            // 1. 代理 TUN、本机虚拟机网桥及链路本地地址统一沉底，避免误占首位。
            if (IsProxyBenchmarkRange(bytes)
                || string.Equals(name, "Meta", StringComparison.OrdinalIgnoreCase)
                || ContainsAny(combined, ProxyKeywords))
            {
                return (DirectIpCandidateCategory.LowPriority, "代理");
            }

            if (ContainsAny(combined, LocalVmKeywords))
                return (DirectIpCandidateCategory.LowPriority, "虚拟网卡");

            if (IsLinkLocalRange(bytes))
                return (DirectIpCandidateCategory.LowPriority, "链路本地");

            // 2. 虚拟局域网组网工具排第 1，便于跨网联机时直接复制。
            if (ContainsAny(combined, VirtualLanKeywords) || IsCgnatRange(bytes))
                return (DirectIpCandidateCategory.VirtualLan, "组网");

            // 3. Windows 移动热点等次级虚拟 AP 排在真实局域网之后。
            if (ContainsAny(combined, HotspotKeywords) || (!hasIpv4Gateway && IsWindowsHotspotAddress(bytes)))
                return (DirectIpCandidateCategory.Other, "热点");

            // 4. 具备 IPv4 默认网关的真实 Wi-Fi / 有线网卡排第 2。
            if (hasIpv4Gateway && IsPhysicalLanInterface(interfaceType) && !ContainsAny(combined, NonPhysicalLanKeywords))
                return (DirectIpCandidateCategory.LocalLan, "局域网");

            return (DirectIpCandidateCategory.Other, string.Empty);
        }

        /// <summary>收集当前所有处于启用状态的非回环 IPv4 地址并按联机可能性排序；无结果时依次回退。</summary>
        public static List<DirectIpCandidate> CollectCandidates()
        {
            var raw = new List<DirectIpCandidate>();
            try
            {
                foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up
                        || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                    {
                        continue;
                    }

                    IPInterfaceProperties properties;
                    try
                    {
                        properties = nic.GetIPProperties();
                    }
                    catch
                    {
                        continue;
                    }

                    bool hasIpv4Gateway = HasIpv4Gateway(properties);
                    foreach (UnicastIPAddressInformation unicast in properties.UnicastAddresses)
                    {
                        IPAddress ip = unicast.Address;
                        if (ip.AddressFamily != AddressFamily.InterNetwork)
                            continue;

                        string ipText = ip.ToString();
                        var (category, tag) = Classify(ipText, nic.Name, nic.Description, nic.NetworkInterfaceType, hasIpv4Gateway);
                        raw.Add(new DirectIpCandidate(ipText, nic.Name, category, tag));
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"枚举本机网卡 IPv4 失败，尝试回退主机名解析。{ex.Message}");
            }

            if (raw.Count == 0)
            {
                try
                {
                    foreach (IPAddress ip in Dns.GetHostAddresses(Dns.GetHostName()))
                    {
                        if (ip.AddressFamily != AddressFamily.InterNetwork)
                            continue;

                        string ipText = ip.ToString();
                        var (category, tag) = Classify(ipText, string.Empty, string.Empty, NetworkInterfaceType.Unknown, false);
                        raw.Add(new DirectIpCandidate(ipText, string.Empty, category, tag));
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"主机名解析 IPv4 失败，回退回环地址。{ex.Message}");
                }
            }

            return NormalizeCandidates(raw);
        }

        /// <summary>过滤无效、回环及通配 IPv4，去重并按推荐分组稳定排序；结果为空时兜底返回 127.0.0.1。</summary>
        public static List<DirectIpCandidate> NormalizeCandidates(IEnumerable<DirectIpCandidate> rawCandidates)
        {
            var unique = new List<(DirectIpCandidate Candidate, int Order)>();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            if (rawCandidates != null)
            {
                int index = 0;
                foreach (DirectIpCandidate candidate in rawCandidates)
                {
                    if (!IPAddress.TryParse(candidate.Address, out IPAddress ip)
                        || ip.AddressFamily != AddressFamily.InterNetwork
                        || ip.ToString() != candidate.Address
                        || IPAddress.IsLoopback(ip)
                        || ip.Equals(IPAddress.Any))
                    {
                        continue;
                    }

                    if (seen.Add(candidate.Address))
                        unique.Add((candidate, index++));
                }
            }

            if (unique.Count == 0)
            {
                return new List<DirectIpCandidate>
                {
                    new(LoopbackAddress, "本机回环", DirectIpCandidateCategory.LowPriority, "本机")
                };
            }

            unique.Sort((left, right) =>
            {
                int categoryCompare = left.Candidate.Category.CompareTo(right.Candidate.Category);
                return categoryCompare != 0 ? categoryCompare : left.Order.CompareTo(right.Order);
            });

            var result = new List<DirectIpCandidate>(unique.Count);
            for (int i = 0; i < unique.Count; i++)
                result.Add(unique[i].Candidate);
            return result;
        }

        /// <summary>检查网卡是否配置了有效的非全零 IPv4 默认网关。</summary>
        private static bool HasIpv4Gateway(IPInterfaceProperties properties)
        {
            if (properties?.GatewayAddresses == null)
                return false;

            foreach (GatewayIPAddressInformation gateway in properties.GatewayAddresses)
            {
                IPAddress ip = gateway?.Address;
                if (ip != null && ip.AddressFamily == AddressFamily.InterNetwork && !ip.Equals(IPAddress.Any))
                    return true;
            }
            return false;
        }

        /// <summary>判断网卡类型是否为常见的无线或有线局域网接口。</summary>
        private static bool IsPhysicalLanInterface(NetworkInterfaceType type)
        {
            return type == NetworkInterfaceType.Wireless80211
                || type == NetworkInterfaceType.Ethernet
                || type == NetworkInterfaceType.GigabitEthernet
                || type == NetworkInterfaceType.FastEthernetT
                || type == NetworkInterfaceType.FastEthernetFx;
        }

        /// <summary>判断是否属于常见代理虚拟网卡占用的 198.18.0.0/15 地址段。</summary>
        private static bool IsProxyBenchmarkRange(byte[] bytes)
        {
            return bytes != null && bytes[0] == 198 && (bytes[1] == 18 || bytes[1] == 19);
        }

        /// <summary>判断是否属于链路本地自动分配的 169.254.0.0/16 地址段。</summary>
        private static bool IsLinkLocalRange(byte[] bytes)
        {
            return bytes != null && bytes[0] == 169 && bytes[1] == 254;
        }

        /// <summary>判断是否属于 Tailscale/EasyTier 等组网常用的 100.64.0.0/10 CGNAT 地址段。</summary>
        private static bool IsCgnatRange(byte[] bytes)
        {
            return bytes != null && bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127;
        }

        /// <summary>判断是否属于 Windows 移动热点默认使用的 192.168.137.x 网段。</summary>
        private static bool IsWindowsHotspotAddress(byte[] bytes)
        {
            return bytes != null && bytes[0] == 192 && bytes[1] == 168 && bytes[2] == 137;
        }

        /// <summary>大小写不敏感地检查文本是否包含任一关键字。</summary>
        private static bool ContainsAny(string text, string[] keywords)
        {
            if (string.IsNullOrEmpty(text))
                return false;

            for (int i = 0; i < keywords.Length; i++)
            {
                if (text.IndexOf(keywords[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }
    }
}
