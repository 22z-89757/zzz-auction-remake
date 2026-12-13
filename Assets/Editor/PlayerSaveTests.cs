using System;
using System.IO;
using AuctionRemake.Data;
using NUnit.Framework;

namespace AuctionRemake.EditorTests
{
    /// <summary>用独立临时目录验证存档，避免改动编辑器的真实玩家数据。</summary>
    public sealed class PlayerSaveTests
    {
        private string directory;
        private string MainFile => Path.Combine(directory, "PlayerSave.json");
        private string Backup => Path.Combine(directory, "PlayerSave.backup.json");

        /// <summary>每例使用不同目录。</summary>
        [SetUp]
        public void SetUp() => directory = Path.Combine(Path.GetTempPath(), "AuctionSave-" + Guid.NewGuid().ToString("N"));

        /// <summary>清理当前测试创建的目录。</summary>
        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }

        /// <summary>兼容旧档，昵称经过清理后跨结算和重启保留。</summary>
        [Test]
        public void NicknameSurvivesSettlement()
        {
            var saves = new PlayerSaveService(directory);
            var legacy = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(MainFile));
            legacy.Remove("nickname");
            File.WriteAllText(MainFile, legacy.ToString());
            saves = new PlayerSaveService(directory);
            Assert.IsNull(saves.Notice);
            Assert.AreEqual("", saves.Data.nickname);
            saves.SetNickname("  小<鱼>123456789 ");
            Assert.AreEqual("小鱼123456", new PlayerSaveService(directory).Data.nickname);
            saves.RecordMatch(12345, 100, true);
            var restored = new PlayerSaveService(directory).Data;
            Assert.AreEqual("小鱼123456", restored.nickname);
            Assert.AreEqual(12345, restored.coinBalance);
        }

        /// <summary>检查首次建档、手改大额余额、负收益首局和后续得拍记录。</summary>
        [Test]
        public void EditableBalanceAndStatsSurviveRestart()
        {
            var service = new PlayerSaveService(directory);
            Assert.IsNull(service.Notice);
            Assert.IsTrue(File.Exists(Backup));
            File.WriteAllText(MainFile, File.ReadAllText(MainFile).Replace("10000000", "5000000000"));
            service = new PlayerSaveService(directory);
            Assert.AreEqual(5000000000L, service.Data.coinBalance);
            service.RecordMatch(4999994000L, -6000, false);
            Assert.AreEqual(-6000, service.Data.bestNetProfit);
            service.RecordMatch(5000000000L, 12000, true);
            var data = new PlayerSaveService(directory).Data;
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
            var service = new PlayerSaveService(directory);
            service.RecordMatch(1200, 100, true);
            service.RecordMatch(1000, -200, false);
            File.WriteAllText(MainFile, broken);
            var restored = new PlayerSaveService(directory);
            Assert.AreEqual(1200, restored.Data.coinBalance);
            Assert.AreEqual(1, Directory.GetFiles(directory, "*.invalid").Length);
            Assert.AreEqual(1200, new PlayerSaveService(directory).Data.coinBalance);
        }

        /// <summary>两份均损坏时不得用内存进度覆盖原件。</summary>
        [Test]
        public void ProtectsUnreadableFiles()
        {
            new PlayerSaveService(directory);
            File.WriteAllText(MainFile, "{");
            File.WriteAllText(Backup, "{}");
            var service = new PlayerSaveService(directory);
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
            var service = new PlayerSaveService(MainFile);
            Assert.IsNotEmpty(service.Notice);
            service.RecordMatch(123, 0, false);
            Assert.AreEqual(123, service.Data.coinBalance);
        }
    }
}
