namespace AuctionRemake.Networking
{
    /// <summary>把大厅已解析的房主身份同步交给 Steam 传输组件。</summary>
    public sealed class SteamConnectionAdapter : NetworkConnectionAdapter
    {
        private readonly SteamNetworkTransport transport;
        private readonly ulong hostId;
        private readonly int virtualPort;
        public override Unity.Netcode.NetworkTransport Transport => transport;

        /// <summary>保存已就绪的端点，不发起任何网络请求。</summary>
        public SteamConnectionAdapter(SteamNetworkTransport transport, ulong hostId, int virtualPort = 0)
        {
            this.transport = transport;
            this.hostId = hostId;
            this.virtualPort = virtualPort;
        }

        /// <summary>检查传输组件、角色和 Steam 端点；禁用 Steam 的平台直接拒绝启动。</summary>
        public override string GetValidationError(NetworkSessionRole role)
        {
#if UNITY_ANDROID || DISABLESTEAMWORKS
            return SteamRuntime.MobileUnavailableMessage;
#else
            if (transport == null || !transport.isActiveAndEnabled) return "Steam 传输组件不可用。";
            if (role is not (NetworkSessionRole.Host or NetworkSessionRole.Client)) return "Steam 仅支持房主和客户端。";
            var identity = new Steamworks.CSteamID(hostId);
            if (!identity.IsValid() || !identity.BIndividualAccount()) return "Steam 房主身份无效。";
            if (virtualPort is < 0 or > 65535) return "Steam 虚拟端口无效。";
            return null;
#endif
        }

        /// <summary>为随后的 NGO 启动写入连接参数。</summary>
        public override void Configure(NetworkSessionRole role) => transport.Configure(hostId, virtualPort);
    }
}
