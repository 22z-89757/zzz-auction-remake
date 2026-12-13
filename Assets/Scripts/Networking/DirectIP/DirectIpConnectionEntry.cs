using Unity.Netcode.Transports.UTP;
using UnityEngine;

namespace AuctionRemake.Networking
{
    /// <summary>为直连操作组装适配器，并交给会话启动。</summary>
    [DisallowMultipleComponent]
    public sealed class DirectIpConnectionEntry : MonoBehaviour
    {
        [SerializeField] private NetworkSession session;
        [SerializeField] private UnityTransport transport;

        /// <summary>获取用于读取状态、订阅事件和退出的会话。</summary>
        public NetworkSession Session => session;

        /// <summary>用指定监听地址和端口创建监听服务器。</summary>
        public bool StartHost(string listenAddress, int port)
        {
            return session.StartHost(new DirectIpConnectionAdapter(transport, listenAddress, port));
        }

        /// <summary>连接到指定的 IPv4 地址和端口。</summary>
        public bool Connect(string address, int port)
        {
            return session.Connect(new DirectIpConnectionAdapter(transport, address, port));
        }

        /// <summary>用指定监听地址和端口启动独立服务器。</summary>
        public bool StartServer(string listenAddress, int port)
        {
            return session.StartServer(new DirectIpConnectionAdapter(transport, listenAddress, port));
        }
    }
}
