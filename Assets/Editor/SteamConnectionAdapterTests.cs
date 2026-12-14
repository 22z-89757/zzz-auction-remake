using AuctionRemake.Networking;
using NUnit.Framework;
using UnityEngine;

namespace AuctionRemake.EditorTests
{
    /// <summary>验证适配器仅依赖已准备的连接参数，不需要登录 Steam。</summary>
    public sealed class SteamConnectionAdapterTests
    {
        private const ulong User = 76561197960265729UL;
        private SteamNetworkTransport transport;

        /// <summary>创建无 NetworkManager 和 SDK 初始化的独立传输组件。</summary>
        [SetUp]
        public void SetUp()
        {
            transport = new GameObject("Steam adapter test").AddComponent<SteamNetworkTransport>();
        }

        /// <summary>释放临时对象，避免测试间共享传输状态。</summary>
        [TearDown]
        public void TearDown() => Object.DestroyImmediate(transport.gameObject);

        /// <summary>有效端点可同步配置房主与客户端，适配器保留原传输组件。</summary>
        [Test]
        public void SupportsHostAndClient()
        {
            var adapter = new SteamConnectionAdapter(transport, User);
            Assert.AreSame(transport, adapter.Transport);
            Assert.IsNull(adapter.GetValidationError(NetworkSessionRole.Host));
            Assert.IsNull(adapter.GetValidationError(NetworkSessionRole.Client));
            adapter.Configure(NetworkSessionRole.Host);
            adapter.Configure(NetworkSessionRole.Client);
        }

        /// <summary>拒绝独立服务器、未指定角色和不可用的传输组件。</summary>
        [Test]
        public void RejectsMissingTransportAndUnsupportedRoles()
        {
            var adapter = new SteamConnectionAdapter(transport, User);
            Assert.IsNotNull(adapter.GetValidationError(NetworkSessionRole.Server));
            Assert.IsNotNull(adapter.GetValidationError(NetworkSessionRole.None));
            Assert.IsNotNull(new SteamConnectionAdapter(null, User).GetValidationError(NetworkSessionRole.Host));
            transport.enabled = false;
            Assert.IsNotNull(adapter.GetValidationError(NetworkSessionRole.Client));
        }

        /// <summary>无效身份、大厅编号和越界端口不能用于建立 P2P 端点。</summary>
        [Test]
        public void RejectsInvalidEndpoints()
        {
            foreach (ulong id in new[] { 0UL, 1UL, 109775241000000001UL })
                Assert.IsNotNull(new SteamConnectionAdapter(transport, id).GetValidationError(NetworkSessionRole.Client));
            foreach (int port in new[] { -1, 65536 })
                Assert.IsNotNull(new SteamConnectionAdapter(transport, User, port).GetValidationError(NetworkSessionRole.Host));
        }
    }
}
