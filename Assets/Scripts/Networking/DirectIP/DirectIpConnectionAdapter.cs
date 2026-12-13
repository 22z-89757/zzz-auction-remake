using System.Net;
using System.Net.Sockets;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;

namespace AuctionRemake.Networking
{
    /// <summary>校验 IPv4 直连地址和端口，并配置 Unity Transport。</summary>
    public sealed class DirectIpConnectionAdapter : NetworkConnectionAdapter
    {
        private readonly UnityTransport transport;
        private readonly string address;
        private readonly int port;

        /// <summary>记录本次直连启动使用的组件、地址和端口。</summary>
        public DirectIpConnectionAdapter(UnityTransport transport, string address, int port)
        {
            this.transport = transport;
            this.address = address?.Trim();
            this.port = port;
        }

        /// <summary>获取本次直连使用的传输组件。</summary>
        public override NetworkTransport Transport => transport;

        /// <summary>检查 IPv4 格式、客户端目标地址和 UDP 端口范围。</summary>
        public override string GetValidationError(NetworkSessionRole role)
        {
            if (!IPAddress.TryParse(address, out var ipv4) || ipv4.AddressFamily != AddressFamily.InterNetwork
                || ipv4.ToString() != address || (role == NetworkSessionRole.Client && ipv4.Equals(IPAddress.Any)))
            {
                return "请输入有效的 IPv4 地址。客户端需要填写服务器的实际地址。";
            }

            return port is < 1 or > ushort.MaxValue ? "UDP 端口必须在 1 至 65535 之间。" : null;
        }

        /// <summary>将目标地址或监听地址写入 Unity Transport。</summary>
        public override void Configure(NetworkSessionRole role)
        {
            // 服务端配置保留本机目标地址，实际监听地址由本次启动参数指定。
            if (role == NetworkSessionRole.Client)
            {
                transport.SetConnectionData(true, address, (ushort)port);
            }
            else
            {
                transport.SetConnectionData(true, "127.0.0.1", (ushort)port, address);
            }
        }
    }
}
