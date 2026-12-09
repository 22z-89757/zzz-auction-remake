using Unity.Netcode;

namespace AuctionRemake.Networking
{
    /// <summary>提供一次 NGO 会话启动所需的传输组件和连接配置。</summary>
    public abstract class NetworkConnectionAdapter
    {
        /// <summary>获取本次启动使用的 NGO 传输组件。</summary>
        public abstract NetworkTransport Transport { get; }

        /// <summary>按会话角色校验参数，失败时返回原因。</summary>
        public abstract string GetValidationError(NetworkSessionRole role);

        /// <summary>为指定角色应用已校验的连接配置。</summary>
        public abstract void Configure(NetworkSessionRole role);
    }
}
