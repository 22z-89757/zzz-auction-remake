using System;
using System.IO;
using AuctionRemake.Data;
using NUnit.Framework;
using UnityEditor;

namespace AuctionRemake.EditorTests
{
    /// <summary>用独立临时目录验证存档，避免改动编辑器的真实玩家数据。</summary>
    public sealed class PlayerSaveTests
    {
        private string directory;
        private long initialBalance;
        private string MainFile => Path.Combine(directory, "PlayerSave.json");
        private string Backup => Path.Combine(directory, "PlayerSave.backup.json");

        /// <summary>每例使用不同目录。</summary>
        [SetUp]
        public void SetUp()
        {
            directory = Path.Combine(Path.GetTempPath(), "AuctionSave-" + Guid.NewGuid().ToString("N"));
            var settings = AssetDatabase.LoadAssetAtPath<AuctionPhaseSettings>("Assets/Data/SOdata/AuctionPhaseSettings.asset");
            initialBalance = settings.PlayerProfile.InitialBalance;
        }

        /// <summary>与大厅共用玩家档案配置，存档写入独立测试目录。</summary>
        private PlayerSaveService OpenSave() => new PlayerSaveService(directory, initialBalance);

        /// <summary>清理当前测试创建的目录。</summary>
        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }

        /// <summary>初始配置只影响新档，重新加载时保留原余额，包括零和大额余额。</summary>
        [TestCase(0L)]
        [TestCase(5000000000L)]
        public void ChangingInitialBalanceDoesNotResetExistingSave(long balance)
        {
            Assert.AreEqual(balance, new PlayerSaveService(directory, balance).Data.coinBalance);
            Assert.AreEqual(balance, new PlayerSaveService(directory, balance + 1).Data.coinBalance);
        }

        /// <summary>兼容旧档，昵称经过清理后跨结算和重启保留。</summary>
        [Test]
        public void NicknameSurvivesSettlement()
        {
            var saves = OpenSave();
            var legacy = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(MainFile));
            legacy.Remove("nickname");
            File.WriteAllText(MainFile, legacy.ToString());
            saves = OpenSave();
            Assert.IsNull(saves.Notice);
            Assert.AreEqual("", saves.Data.nickname);
            saves.SetNickname("  小<鱼>123456789 ");
            Assert.AreEqual("小鱼123456", OpenSave().Data.nickname);
            saves.RecordMatch(12345, 100, true);
            var restored = OpenSave().Data;
            Assert.AreEqual("小鱼123456", restored.nickname);
            Assert.AreEqual(12345, restored.coinBalance);
        }

        /// <summary>检查首次建档、手改大额余额、负收益首局和后续得拍记录。</summary>
        [Test]
        public void EditableBalanceAndStatsSurviveRestart()
        {
            var service = OpenSave();
            Assert.IsNull(service.Notice);
            Assert.IsTrue(File.Exists(Backup));
            Assert.AreEqual(initialBalance, service.Data.coinBalance);
            var json = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(MainFile));
            json["coinBalance"] = 5000000000L;
            File.WriteAllText(MainFile, json.ToString());
            service = OpenSave();
            Assert.AreEqual(5000000000L, service.Data.coinBalance);
            service.RecordMatch(4999994000L, -6000, false);
            Assert.AreEqual(-6000, service.Data.bestNetProfit);
            service.RecordMatch(5000000000L, 12000, true);
            var data = OpenSave().Data;
            Assert.AreEqual(2, data.totalMatches);
            Assert.AreEqual(1, data.totalWins);
            Assert.AreEqual(6000, data.totalNetProfit);
            Assert.AreEqual(12000, data.bestNetProfit);
            Assert.AreEqual(5000000000L, data.coinBalance);
        }

        /// <summary>主档损坏时恢复上一份有效记录，原件可追溯。</summary>
        [TestCase("{")]
        [TestCase("{}")]
        [TestCase("invalid")]
        public void RestoresBackup(string broken)
        {
            var service = OpenSave();
            service.RecordMatch(1200, 100, true);
            service.RecordMatch(1000, -200, false);
            File.WriteAllText(MainFile, broken);
            var restored = OpenSave();
            Assert.AreEqual(1200, restored.Data.coinBalance);
            Assert.AreEqual(1, Directory.GetFiles(directory, "*.invalid").Length);
            Assert.AreEqual(1200, OpenSave().Data.coinBalance);
        }

        /// <summary>两份均损坏时不得用内存进度覆盖原件。</summary>
        [Test]
        public void ProtectsUnreadableFiles()
        {
            OpenSave();
            File.WriteAllText(MainFile, "{");
            File.WriteAllText(Backup, "{}");
            var service = OpenSave();
            Assert.IsNotEmpty(service.Notice);
            service.RecordMatch(5, 1, true);
            Assert.AreEqual("{", File.ReadAllText(MainFile));
            Assert.AreEqual("{}", File.ReadAllText(Backup));
        }

        /// <summary>模拟不可写目录，错误应反馈给界面并允许本次继续游戏。</summary>
        [Test]
        public void ReportsUnavailableDirectory()
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(MainFile, "blocked");
            var service = new PlayerSaveService(MainFile, initialBalance);
            Assert.IsNotEmpty(service.Notice);
            service.RecordMatch(123, 0, false);
            Assert.AreEqual(123, service.Data.coinBalance);
        }
    }
}
