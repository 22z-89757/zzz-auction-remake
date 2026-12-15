using System.Reflection;
using AuctionRemake.UI.Lobby;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace AuctionRemake.EditorTests
{
    /// <summary>验证桌面显示模式、窗口分辨率和大厅设置弹窗。</summary>
    public sealed class LobbyDisplaySettingsTests
    {
        /// <summary>全屏始终跟随桌面尺寸，两档窗口使用各自的固定分辨率。</summary>
        [TestCase(true, false, 3440, 1440)]
        [TestCase(true, true, 3440, 1440)]
        [TestCase(false, false, 1920, 1080)]
        [TestCase(false, true, 2560, 1440)]
        public void ResolvesDisplaySize(bool full, bool large, int width, int height)
        {
            var desktop = new Vector2Int(3440, 1440);
            Assert.AreEqual(new Vector2Int(width, height), LobbyDisplaySettings.ResolutionFor(full, large, desktop));
        }

        /// <summary>使用实际预制体验证窗口选项互斥，取消、遮罩和离开大厅不会提交修改。</summary>
        [Test]
        public void AppliesOnlyConfirmedOptions()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<LobbyDisplaySettings>("Assets/Prefab/UI/LobbyDisplaySettings.prefab");
            var panel = Object.Instantiate(prefab);
            var other = Object.Instantiate(prefab);
            var restore = typeof(LobbyDisplaySettings).GetMethod("Restore", BindingFlags.Static | BindingFlags.NonPublic);
            try
            {
                // 编辑模式不会自动调用普通组件的生命周期方法。
                restore.Invoke(null, null);
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                typeof(LobbyDisplaySettings).GetMethod("Awake", flags).Invoke(panel, null);
                typeof(LobbyDisplaySettings).GetMethod("Awake", flags).Invoke(other, null);
                using var data = new SerializedObject(panel);
                var dialog = (GameObject)data.FindProperty("dialog").objectReferenceValue;
                var open = GetButton(data, "open");
                var hd = GetButton(data, "hd");
                var qhd = GetButton(data, "qhd");
                Assert.IsFalse(dialog.activeSelf);
                open.onClick.Invoke();
                Assert.IsTrue(dialog.activeSelf);
                Assert.IsFalse(hd.interactable || qhd.interactable);
                GetButton(data, "windowed").onClick.Invoke();
                Assert.IsTrue(hd.interactable && qhd.interactable);
                var selected = hd.image.color;
                qhd.onClick.Invoke();
                Assert.AreNotEqual(selected, hd.image.color);
                Assert.AreEqual(selected, qhd.image.color);
                GetButton(data, "apply").onClick.Invoke();
                Assert.IsFalse(dialog.activeSelf);

                // 从另一入口打开应继承已应用的 2K 窗口，取消修改后原入口仍显示 2K。
                using var otherData = new SerializedObject(other);
                GetButton(otherData, "open").onClick.Invoke();
                Assert.IsTrue(GetButton(otherData, "qhd").interactable);
                Assert.AreEqual(selected, GetButton(otherData, "qhd").image.color);
                GetButton(otherData, "fullscreen").onClick.Invoke();
                GetButton(otherData, "cancel").onClick.Invoke();

                foreach (string dismiss in new[] { "cancel", "backdrop" })
                {
                    open.onClick.Invoke();
                    Assert.AreEqual(selected, qhd.image.color);
                    hd.onClick.Invoke();
                    GetButton(data, dismiss).onClick.Invoke();
                    Assert.IsFalse(dialog.activeSelf);
                }
                open.onClick.Invoke();
                Assert.AreEqual(selected, qhd.image.color);
                GetButton(data, "fullscreen").onClick.Invoke();
                Assert.IsFalse(hd.interactable || qhd.interactable);
                typeof(LobbyDisplaySettings).GetMethod("OnDisable", flags).Invoke(panel, null);
                Assert.IsFalse(dialog.activeSelf);
                open.onClick.Invoke();
                Assert.AreEqual(selected, qhd.image.color);
            }
            finally
            {
                Object.DestroyImmediate(panel.gameObject);
                Object.DestroyImmediate(other.gameObject);
                restore.Invoke(null, null);
            }
        }

        /// <summary>按预制体序列化引用查找按钮，避免依赖显示文案。</summary>
        private static Button GetButton(SerializedObject data, string field)
            => (Button)data.FindProperty(field).objectReferenceValue;
    }
}
