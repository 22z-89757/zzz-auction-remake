using System.Collections.Generic;
using System.Net.NetworkInformation;
using AuctionRemake.Networking;
using AuctionRemake.UI.Start;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;

namespace AuctionRemake.EditorTests
{
    /// <summary>验证直连全网卡监听候选 IP 解析与独立下拉复制小面板的交互和隔离行为。</summary>
    public sealed class DirectIpCopyMenuTests
    {
        private GameObject drawerRoot;
        private Button copyButton;
        private Text copyLabel;
        private Text roomAddress;

        /// <summary>搭建最小化的房间抽屉节点，复用与主场景一致的按钮与地址提示层级。</summary>
        [SetUp]
        public void SetUp()
        {
            drawerRoot = new GameObject("Details", typeof(RectTransform));

            var copyObject = new GameObject("Copy", typeof(RectTransform), typeof(Image), typeof(Button));
            copyObject.transform.SetParent(drawerRoot.transform, false);
            copyButton = copyObject.GetComponent<Button>();

            var labelObject = new GameObject("Label", typeof(RectTransform), typeof(Text));
            labelObject.transform.SetParent(copyObject.transform, false);
            copyLabel = labelObject.GetComponent<Text>();
            copyLabel.text = "复制地址";

            var addressObject = new GameObject("Address Hint", typeof(RectTransform), typeof(Text));
            addressObject.transform.SetParent(drawerRoot.transform, false);
            roomAddress = addressObject.GetComponent<Text>();
        }

        /// <summary>清理临时测试 UI 对象。</summary>
        [TearDown]
        public void TearDown() => Object.DestroyImmediate(drawerRoot);

        /// <summary>验证 0.0.0.0 通配监听地址判定逻辑。</summary>
        [Test]
        public void DetectsAnyListenAddress()
        {
            Assert.IsTrue(DirectIpCandidateResolver.IsAnyListenAddress("0.0.0.0"));
            Assert.IsTrue(DirectIpCandidateResolver.IsAnyListenAddress(" 0.0.0.0 "));
            Assert.IsFalse(DirectIpCandidateResolver.IsAnyListenAddress("127.0.0.1"));
            Assert.IsFalse(DirectIpCandidateResolver.IsAnyListenAddress("192.168.1.23"));
            Assert.IsFalse(DirectIpCandidateResolver.IsAnyListenAddress(""));
            Assert.IsFalse(DirectIpCandidateResolver.IsAnyListenAddress(null));
        }

        /// <summary>验证加入房间单输入框对 IP:端口、中文冒号、省略端口和异常格式的解析。</summary>
        [Test]
        public void ParsesSingleFieldJoinEndpoint()
        {
            Assert.IsTrue(DirectIpCandidateResolver.TryParseEndpoint(" 192.168.3.80:8888 ", 7777, out string ip, out int port, out string error));
            Assert.AreEqual("192.168.3.80", ip);
            Assert.AreEqual(8888, port);
            Assert.IsNull(error);

            Assert.IsTrue(DirectIpCandidateResolver.TryParseEndpoint("10.147.20.5：7777", 7777, out ip, out port, out error));
            Assert.AreEqual("10.147.20.5", ip);
            Assert.AreEqual(7777, port);
            Assert.IsNull(error);

            Assert.IsTrue(DirectIpCandidateResolver.TryParseEndpoint("192.168.3.80", 7777, out ip, out port, out error));
            Assert.AreEqual("192.168.3.80", ip);
            Assert.AreEqual(7777, port);
            Assert.IsNull(error);

            foreach (string bad in new[] { "", "   ", ":7777", "192.168.3.80:", "192.168.3.80:0", "192.168.3.80:70000", "192.168.3.80:abc", "192.168.3.80:7777:1" })
            {
                Assert.IsFalse(DirectIpCandidateResolver.TryParseEndpoint(bad, 7777, out _, out _, out error), $"应拒绝非法输入: {bad}");
                Assert.IsNotNull(error);
            }
        }

        /// <summary>验证候选 IP 整理会过滤无效/回环/通配地址、去重，并在无可用地址时兜底回环。</summary>
        [Test]
        public void NormalizesAndDeduplicatesCandidates()
        {
            var normalized = DirectIpCandidateResolver.NormalizeCandidates(new[]
            {
                new DirectIpCandidate("127.0.0.1", "Loopback"),
                new DirectIpCandidate("0.0.0.0", "Any"),
                new DirectIpCandidate("::1", "IPv6"),
                new DirectIpCandidate("not-an-ip", "Bad"),
                new DirectIpCandidate("192.168.1.23", "WLAN"),
                new DirectIpCandidate("192.168.1.23", "Duplicate"),
                new DirectIpCandidate("10.147.20.5", "ZeroTier"),
            });

            Assert.AreEqual(2, normalized.Count);
            Assert.AreEqual("192.168.1.23", normalized[0].Address);
            Assert.AreEqual("WLAN", normalized[0].AdapterName);
            Assert.AreEqual("10.147.20.5", normalized[1].Address);
            Assert.AreEqual("ZeroTier", normalized[1].AdapterName);

            var fallback = DirectIpCandidateResolver.NormalizeCandidates(new[]
            {
                new DirectIpCandidate("127.0.0.1", "Loopback"),
                new DirectIpCandidate("0.0.0.0", "Any"),
            });
            Assert.AreEqual(1, fallback.Count);
            Assert.AreEqual("127.0.0.1", fallback[0].Address);
        }

        /// <summary>仅存在单条候选地址时，点击复制直接写入纯 IP:端口且不展开冗余下拉面板。</summary>
        [Test]
        public void CopiesDirectlyWhenOnlyOneCandidateExists()
        {
            string copied = null;
            var menu = new DirectIpCopyMenu(
                copyButton,
                roomAddress,
                () => new List<DirectIpCandidate> { new("192.168.1.23", "WLAN") },
                value => copied = value);

            menu.Refresh(enabled: true, port: 7777, steamActive: false);
            Assert.IsTrue(menu.TryHandleCopy());
            Assert.IsFalse(menu.IsOpen);
            Assert.AreEqual("192.168.1.23:7777", copied);
            StringAssert.Contains("192.168.1.23:7777", roomAddress.text);
        }

        /// <summary>验证按「组网 > 本地局域网 > 热点/其他 > 代理与虚拟网卡」排序且保留全部候选。</summary>
        [Test]
        public void PrioritizesVirtualLanThenLocalLanAboveHotspotAndProxy()
        {
            var raw = new List<DirectIpCandidate>();
            void Add(string ip, string name, string desc, NetworkInterfaceType type, bool hasGateway)
            {
                var (category, tag) = DirectIpCandidateResolver.Classify(ip, name, desc, type, hasGateway);
                raw.Add(new DirectIpCandidate(ip, name, category, tag));
            }

            Add("198.18.0.1", "Meta", "Wintun Userspace Tunnel", NetworkInterfaceType.Unknown, true);
            Add("172.24.16.1", "vEthernet (WSL)", "Hyper-V Virtual Ethernet Adapter", NetworkInterfaceType.Ethernet, false);
            Add("192.168.137.1", "本地连接* 2", "Microsoft Wi-Fi Direct Virtual Adapter", NetworkInterfaceType.Wireless80211, false);
            Add("192.168.3.80", "WLAN", "Intel Wi-Fi 6 AX201", NetworkInterfaceType.Wireless80211, true);
            Add("10.147.20.5", "ZeroTier One", "ZeroTier Virtual Port", NetworkInterfaceType.Ethernet, false);
            Add("100.88.1.2", "Tailscale", "Tailscale Tunnel", NetworkInterfaceType.Tunnel, false);

            var sorted = DirectIpCandidateResolver.NormalizeCandidates(raw);

            Assert.AreEqual(6, sorted.Count);
            Assert.AreEqual("10.147.20.5", sorted[0].Address);
            Assert.AreEqual(DirectIpCandidateCategory.VirtualLan, sorted[0].Category);
            Assert.AreEqual("组网", sorted[0].CategoryTag);

            Assert.AreEqual("100.88.1.2", sorted[1].Address);
            Assert.AreEqual(DirectIpCandidateCategory.VirtualLan, sorted[1].Category);

            Assert.AreEqual("192.168.3.80", sorted[2].Address);
            Assert.AreEqual(DirectIpCandidateCategory.LocalLan, sorted[2].Category);
            Assert.AreEqual("局域网", sorted[2].CategoryTag);

            Assert.AreEqual("192.168.137.1", sorted[3].Address);
            Assert.AreEqual(DirectIpCandidateCategory.Other, sorted[3].Category);
            Assert.AreEqual("热点", sorted[3].CategoryTag);

            Assert.AreEqual("198.18.0.1", sorted[4].Address);
            Assert.AreEqual(DirectIpCandidateCategory.LowPriority, sorted[4].Category);
            Assert.AreEqual("代理", sorted[4].CategoryTag);

            Assert.AreEqual("172.24.16.1", sorted[5].Address);
            Assert.AreEqual(DirectIpCandidateCategory.LowPriority, sorted[5].Category);
            Assert.AreEqual("虚拟网卡", sorted[5].CategoryTag);
        }

        /// <summary>存在多条候选地址时展开加宽的独立小面板并显示分组标签，点击条目只复制纯 IP:端口。</summary>
        [Test]
        public void OpensDropdownAndCopiesSelectedCandidate()
        {
            string copied = null;
            var menu = new DirectIpCopyMenu(
                copyButton,
                roomAddress,
                () => new List<DirectIpCandidate>
                {
                    new("10.147.20.5", "ZeroTier", DirectIpCandidateCategory.VirtualLan, "组网"),
                    new("192.168.1.23", "WLAN", DirectIpCandidateCategory.LocalLan, "局域网"),
                },
                value => copied = value);

            menu.Refresh(enabled: true, port: 7777, steamActive: false);
            Assert.IsTrue(menu.TryHandleCopy());
            Assert.IsTrue(menu.IsOpen);

            var layoutRect = (RectTransform)menu.LayoutRoot.transform;
            Assert.GreaterOrEqual(layoutRect.rect.width, 300f);

            Transform content = menu.LayoutRoot.transform.Find("Viewport/Content");
            Assert.IsNotNull(content);
            Assert.AreEqual(2, content.childCount);
            Assert.AreEqual("[组网]", content.GetChild(0).Find("Tag").GetComponent<Text>().text);
            Assert.AreEqual("[局域网]", content.GetChild(1).Find("Tag").GetComponent<Text>().text);

            Button secondItem = content.GetChild(1).GetComponent<Button>();
            secondItem.onClick.Invoke();

            Assert.AreEqual("192.168.1.23:7777", copied);
            Assert.IsFalse(menu.IsOpen);
            StringAssert.Contains("192.168.1.23:7777", roomAddress.text);
        }

        /// <summary>Steam 联机模式下独立小面板保持关闭，不篡改 Steam 按钮文案与房间号文本。</summary>
        [Test]
        public void StaysInactiveAndUntouchedInSteamMode()
        {
            var menu = new DirectIpCopyMenu(
                copyButton,
                roomAddress,
                () => new List<DirectIpCandidate>
                {
                    new("192.168.1.23", "WLAN"),
                    new("10.147.20.5", "ZeroTier"),
                },
                _ => { });

            copyLabel.text = "复制";
            roomAddress.text = "109775241000000001";
            menu.Refresh(enabled: false, port: 0, steamActive: true);

            Assert.IsFalse(menu.IsOpen);
            Assert.IsFalse(menu.LayoutRoot.activeSelf);
            Assert.IsFalse(menu.TryHandleCopy());
            Assert.AreEqual("复制", copyLabel.text);
            Assert.AreEqual("109775241000000001", roomAddress.text);
        }

        /// <summary>收起父级房间抽屉时，独立候选 IP 下拉面板自动关闭。</summary>
        [Test]
        public void AutoClosesWhenDrawerIsHidden()
        {
            var menu = new DirectIpCopyMenu(
                copyButton,
                roomAddress,
                () => new List<DirectIpCandidate>
                {
                    new("192.168.1.23", "WLAN"),
                    new("10.147.20.5", "ZeroTier"),
                },
                _ => { });

            menu.Refresh(enabled: true, port: 7777, steamActive: false);
            Assert.IsTrue(menu.TryHandleCopy());
            Assert.IsTrue(menu.IsOpen);

            drawerRoot.SetActive(false);
            drawerRoot.SetActive(true);

            Assert.IsFalse(menu.IsOpen);
            Assert.IsFalse(menu.LayoutRoot.activeSelf);
        }
    }
}
