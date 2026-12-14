using System.Linq;
using AuctionRemake.UI;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace AuctionRemake.EditorTests
{
    /// <summary>在棋盘预览场景中验证奖励确认与主动退出分别调用正确的返回操作。</summary>
    public sealed class AuctionBoardNavigationTests
    {
        /// <summary>普通玩家等待房主带队，只有明确确认退出才会断开自己的连接。</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void RewardAndConfirmedExitRespectRoomRole(bool isHost)
        {
            var scene = EditorSceneManager.OpenPreviewScene("Assets/Scenes/AuctionBoardScene.unity");
            try
            {
                var navigation = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<AuctionBoardNavigation>(true)).Single();
                using var data = new SerializedObject(navigation);
                var reward = (Button)data.FindProperty("rewardConfirmButton").objectReferenceValue;
                var back = (Button)data.FindProperty("backButton").objectReferenceValue;
                var dialog = (GameObject)data.FindProperty("exitConfirmDialog").objectReferenceValue;
                var confirm = (Button)data.FindProperty("exitConfirmButton").objectReferenceValue;
                var cancel = data.FindProperty("exitCancelButtons");
                int returns = 0, exits = 0;
                navigation.Bind(isHost, () => returns++, () => exits++, () => { }, () => { });

                Assert.AreEqual(isHost, reward.interactable);
                Assert.AreEqual(isHost ? "确认" : "等待房主返回", reward.GetComponentInChildren<Text>(true).text);
                // 直接调用事件绕过按钮禁用状态，确保客户端也没有绑定退出回调。
                reward.onClick.Invoke();
                Assert.AreEqual(isHost ? 1 : 0, returns);
                Assert.AreEqual(0, exits);
                returns = 0;

                for (int i = 0; i < cancel.arraySize; i++)
                {
                    back.onClick.Invoke();
                    Assert.IsTrue(dialog.activeSelf);
                    ((Button)cancel.GetArrayElementAtIndex(i).objectReferenceValue).onClick.Invoke();
                    Assert.IsFalse(dialog.activeSelf);
                    Assert.AreEqual(0, returns + exits);
                }

                back.onClick.Invoke();
                var message = (Text)data.FindProperty("exitMessage").objectReferenceValue;
                if (!isHost)
                    Assert.AreEqual("你不是房主，会直接退出房间回到开始菜单，确认退出吗？", message.text.Replace("\n", ""));
                confirm.onClick.Invoke();
                confirm.onClick.Invoke();
                Assert.IsFalse(dialog.activeSelf);
                Assert.AreEqual(isHost ? 1 : 0, returns);
                Assert.AreEqual(isHost ? 0 : 1, exits);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }
    }
}
