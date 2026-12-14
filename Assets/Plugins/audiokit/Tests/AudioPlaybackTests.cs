using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace audiokit.Tests
{
    /// <summary>验证三维音效、冷却和音源复用。</summary>
    public sealed class AudioPlaybackTests
    {
        private AudioManager manager;
        private AudioClip clip;

        /// <summary>创建测试管理器和临时音频。</summary>
        [SetUp]
        public void SetUp()
        {
            manager = new GameObject("AudioTest").AddComponent<AudioManager>();
            clip = AudioClip.Create("AudioTestClip", 44100, 1, 44100, false);
        }

        /// <summary>释放测试物体并等待销毁完成。</summary>
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Object.Destroy(manager.gameObject);
            Object.Destroy(clip);
            yield return null;
        }

        /// <summary>验证目标跟随、重复抑制及回收后恢复二维播放。</summary>
        [UnityTest]
        public IEnumerator FollowTargetMovesAndRecycledSourceReturnsTo2D()
        {
            var bird = new GameObject("Bird");
            bird.transform.SetParent(manager.transform);
            var handle = manager.PlaySoundFollow(clip, bird.transform, loop: true, minInterval: 1f);
            Assert.IsTrue(handle.IsValid);
            Assert.IsFalse(manager.PlaySoundFollow(clip, bird.transform, minInterval: 1f).IsValid);
            var other = new GameObject("SecondBird");
            other.transform.SetParent(manager.transform);
            Assert.IsTrue(manager.PlaySoundFollow(clip, other.transform, loop: true, minInterval: 1f).IsValid);
            var source = manager.GetComponentsInChildren<AudioSource>()[0];
            bird.transform.position = new Vector3(4f, 0f, -2f);
            yield return null;
            yield return null;
            Assert.AreEqual(bird.transform.position, source.transform.position);
            Assert.AreEqual(1f, source.spatialBlend);
            Object.Destroy(bird);
            yield return null;
            yield return null;
            Assert.IsFalse(handle.IsValid);
            Assert.IsTrue(manager.PlaySound(clip).IsValid);
            Assert.AreEqual(0f, source.spatialBlend);
        }
    }
}
