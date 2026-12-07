using Unity.Netcode;

namespace AuctionRemake.Networking.SmokeTest
{
    /// <summary>使用共享计数验证客户端请求和服务端状态同步。</summary>
    public sealed class NetworkCounter : NetworkBehaviour
    {
        private readonly NetworkVariable<int> count = new();

        public int? Count { get; private set; }

        /// <summary>在新会话中初始化计数，并读取服务器当前值。</summary>
        public override void OnNetworkSpawn()
        {
            if (IsServer)
            {
                count.Value = 0;
            }

            Count = count.Value;
            count.OnValueChanged += OnCountChanged;
        }

        /// <summary>移除同步订阅并清空本地显示值。</summary>
        public override void OnNetworkDespawn()
        {
            count.OnValueChanged -= OnCountChanged;
            Count = null;
        }

        /// <summary>由本地已连接的客户端提交一次计数请求。</summary>
        public void RequestIncrement()
        {
            if (IsSpawned && IsClient && NetworkManager.IsConnectedClient)
            {
                IncrementRpc();
            }
        }

        /// <summary>由服务器确认发送者已连接后更新共享计数。</summary>
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void IncrementRpc(RpcParams rpcParams = default)
        {
            if (IsServer && NetworkManager.ConnectedClients.ContainsKey(rpcParams.Receive.SenderClientId))
            {
                count.Value++;
            }
        }

        /// <summary>保存收到的计数，供测试界面显示。</summary>
        private void OnCountChanged(int previous, int current)
        {
            Count = current;
        }
    }
}
