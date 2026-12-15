using System.Reflection;
using AuctionRemake.Networking;
using AuctionRemake.UI.Start;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;

namespace AuctionRemake.EditorTests
{
    /// <summary>验证 Steam 适配器校验逻辑以及移动端禁用 Steam 时的面板置灰与锁定行为。</summary>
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

        /// <summary>桌面端有效端点可同步配置房主与客户端；Android 或禁用 Steam 时拒绝启动。</summary>
        [Test]
        public void SupportsHostAndClient()
        {
            var adapter = new SteamConnectionAdapter(transport, User);
            Assert.AreSame(transport, adapter.Transport);
#if UNITY_ANDROID || DISABLESTEAMWORKS
            Assert.IsNotNull(adapter.GetValidationError(NetworkSessionRole.Host));
            Assert.IsNotNull(adapter.GetValidationError(NetworkSessionRole.Client));
#else
            Assert.IsNull(adapter.GetValidationError(NetworkSessionRole.Host));
            Assert.IsNull(adapter.GetValidationError(NetworkSessionRole.Client));
            adapter.Configure(NetworkSessionRole.Host);
            adapter.Configure(NetworkSessionRole.Client);
#endif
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

        /// <summary>平台不支持 Steam 时，联机方式面板默认切回本地联机、置灰 Steam 卡片且拒绝切换到 Steam。</summary>
        [Test]
        public void DisablesAndGraysOutSteamOptionWhenPlatformUnsupported()
        {
            var root = new GameObject("ConnectionModePanelTest", typeof(RectTransform));
            try
            {
                var panel = root.AddComponent<ConnectionModePanel>();
                var currentLabel = new GameObject("CurrentModeLabel", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
                currentLabel.transform.SetParent(root.transform, false);

                var steamCard = new GameObject("OptionSteam", typeof(RectTransform), typeof(Image), typeof(Button));
                steamCard.transform.SetParent(root.transform, false);
                var steamButton = steamCard.GetComponent<Button>();

                var surface = new GameObject("Surface", typeof(RectTransform), typeof(Image));
                surface.transform.SetParent(steamCard.transform, false);
                var title = new GameObject("Title", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
                title.transform.SetParent(surface.transform, false);
                var description = new GameObject("Description", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
                description.transform.SetParent(surface.transform, false);
                var badge = new GameObject("StatusBadge", typeof(RectTransform), typeof(Image));
                badge.transform.SetParent(surface.transform, false);
                var badgeLabel = new GameObject("Label", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
                badgeLabel.transform.SetParent(badge.transform, false);

                var panelType = typeof(ConnectionModePanel);
                panelType.GetField("currentModeLabel", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(panel, currentLabel);

                var cardField = panelType.GetField("steamOption", BindingFlags.Instance | BindingFlags.NonPublic);
                object cardValue = cardField.GetValue(panel);
                var cardType = cardField.FieldType;
                cardType.GetField("button").SetValue(cardValue, steamButton);
                cardType.GetField("surface").SetValue(cardValue, surface.GetComponent<Image>());
                cardType.GetField("badgeBackground").SetValue(cardValue, badge.GetComponent<Image>());
                cardType.GetField("badgeLabel").SetValue(cardValue, badgeLabel);
                cardField.SetValue(panel, cardValue);

                panel.Initialize(() => null, steamAvailable: false);

                Assert.AreEqual(ConnectionModeOption.Local, panel.SelectedMode);
                Assert.AreEqual("本地联机", currentLabel.text);
                Assert.IsFalse(steamButton.interactable);
                Assert.AreEqual("不可用", badgeLabel.text);
                StringAssert.Contains("手机端不可用", description.text);

                panel.SelectSteamTest();
                Assert.AreEqual(ConnectionModeOption.Local, panel.SelectedMode);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
