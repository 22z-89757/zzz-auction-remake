using System;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace AuctionRemake.Data
{
    /// <summary>客户端本地档案。金额和收益分开记录，得拍率由两个计数推算。</summary>
    [Serializable]
    public sealed class PlayerSaveData
    {
        public const int NicknameLimit = 8;
        public string nickname = "";

        /// <summary>过滤控制字符和富文本标记，截断过长的昵称。</summary>
        public static string CleanNickname(string value)
        {
            var text = new StringBuilder();
            foreach (char c in (value ?? "").Trim())
            {
                if (char.IsControl(c) || char.IsSurrogate(c) || c == '<' || c == '>' ||
                    char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format) continue;
                text.Append(c);
                if (text.Length == NicknameLimit) break;
            }
            return text.ToString().Trim();
        }

        public int saveVersion = 1;
        public long coinBalance;
        public int totalMatches;
        public int totalWins;
        public long totalNetProfit;
        public long bestNetProfit;

        /// <summary>根据本席结算结果生成下一份档案，首局亏损也按真实收益记录。</summary>
        public PlayerSaveData AfterMatch(long balance, long profit, bool won)
        {
            if (balance < 0) throw new ArgumentOutOfRangeException(nameof(balance));
            return new PlayerSaveData
            {
                nickname = nickname,
                coinBalance = balance,
                totalMatches = checked(totalMatches + 1),
                totalWins = checked(totalWins + (won ? 1 : 0)),
                totalNetProfit = checked(totalNetProfit + profit),
                bestNetProfit = totalMatches == 0 ? profit : Math.Max(bestNetProfit, profit)
            };
        }
    }

    /// <summary>管理可编辑的本地 JSON，写入前先完成临时文件，保留上一份有效存档。</summary>
    public sealed class PlayerSaveService
    {
        private readonly string path;
        private readonly string backup;
        private bool readOnly;
        public PlayerSaveData Data { get; private set; }
        public string Notice { get; private set; }
        public event Action Changed;

        /// <summary>Windows 构建使用可执行文件旁的 Save，编辑器和其他平台使用用户数据目录。</summary>
        public static string GetDirectory()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            return Path.Combine(Path.GetDirectoryName(Application.dataPath), "Save");
#else
            return Path.Combine(Application.persistentDataPath, "Save");
#endif
        }

        /// <summary>用配置余额初始化新档，已有主档或备份时完整读取原有资产和战绩。</summary>
        public PlayerSaveService(string directory, long initialBalance)
        {
            if (initialBalance < 0) throw new ArgumentOutOfRangeException(nameof(initialBalance));
            Data = new PlayerSaveData { coinBalance = initialBalance };
            path = Path.Combine(directory, "PlayerSave.json");
            backup = Path.Combine(directory, "PlayerSave.backup.json");
            try
            {
                Directory.CreateDirectory(directory);
                if (!File.Exists(path) && !File.Exists(backup))
                {
                    Write();
                    return;
                }
                if (File.Exists(path))
                {
                    try
                    {
                        Data = Read(path);
                        return;
                    }
                    catch (Exception ex) when (ex is JsonException || ex is InvalidDataException ||
                        ex is OverflowException || ex is FormatException)
                    {
                        if (!File.Exists(backup)) throw;
                    }
                }
                Data = Read(backup);
                // 保留损坏的原件，避免恢复时覆盖有效备份。
                if (File.Exists(path)) File.Move(path, path + "." + Guid.NewGuid().ToString("N") + ".invalid");
                Write();
                Notice = "已从备份恢复存档。";
            }
            catch (Exception ex)
            {
                readOnly = true;
                Notice = $"存档不可用，本次进度仅保留在内存。请检查 {path} 及目录权限。{ex.Message}";
            }
        }

        /// <summary>完整校验字段和取值，保留不支持的版本供新版程序处理。</summary>
        private static PlayerSaveData Read(string file)
        {
            var json = JObject.Parse(File.ReadAllText(file), new JsonLoadSettings
            {
                DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error
            });
            foreach (string key in new[] { "saveVersion", "coinBalance", "totalMatches", "totalWins", "totalNetProfit", "bestNetProfit" })
                if (json[key]?.Type != JTokenType.Integer) throw new InvalidDataException($"缺少整数或格式错误：{key}");
            if ((long)json["saveVersion"] != 1) throw new NotSupportedException("不支持此存档版本。");
            var data = new PlayerSaveData
            {
                nickname = PlayerSaveData.CleanNickname(json["nickname"]?.Type == JTokenType.String ? (string)json["nickname"] : null),
                coinBalance = (long)json["coinBalance"],
                totalMatches = (int)json["totalMatches"],
                totalWins = (int)json["totalWins"],
                totalNetProfit = (long)json["totalNetProfit"],
                bestNetProfit = (long)json["bestNetProfit"]
            };
            if (data.coinBalance < 0 || data.totalMatches < 0 || data.totalWins < 0 || data.totalWins > data.totalMatches)
                throw new InvalidDataException("余额、场次或收益无效。");
            return data;
        }

        /// <summary>在同目录原子替换主档，首次创建时同步生成备份。</summary>
        private void Write()
        {
            string temp = path + ".tmp";
            File.WriteAllText(temp, JsonUtility.ToJson(Data, true), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(temp, path, backup);
            else
            {
                File.Move(temp, path);
                if (!File.Exists(backup)) File.Copy(path, backup);
            }
        }

        /// <summary>在开始界面结束输入时单独保存昵称，不影响账户和战绩。</summary>
        public void SetNickname(string value)
        {
            string name = PlayerSaveData.CleanNickname(value);
            if (Data.nickname == name) return;
            Data.nickname = name;
            try
            {
                if (!readOnly) Write();
            }
            catch (Exception ex)
            {
                Notice = $"昵称未能保存。{ex.Message}";
            }
            Changed?.Invoke();
        }

        /// <summary>只接收本机玩家的正式结算，写入失败仍保留内存进度并通知大厅。</summary>
        public void RecordMatch(long balance, long netProfit, bool won)
        {
            try
            {
                Data = Data.AfterMatch(balance, netProfit, won);
                if (!readOnly)
                {
                    Write();
                    Notice = null;
                }
            }
            catch (Exception ex)
            {
                Notice = $"本局未能保存，请检查 {path}。{ex.Message}";
            }
            Changed?.Invoke();
        }
    }
}
