using System.Collections.Generic;
using System.Linq;
using AuctionRemake.Data;
using UnityEngine;

namespace AuctionRemake.Gameplay.Board
{
    /// <summary>按渠道和星级权重抽取不重复的线索，返回已试算的候选，不负责交易和揭示。</summary>
    internal sealed class ClueGenerator
    {
        private readonly AuctionClueCatalog catalog;
        private readonly ClueDrawSettings settings;
        private readonly ClueResolver resolver;
        private readonly System.Random random;
        private int nextId;

        /// <summary>注入规则目录、权重表及与目标解析器共享的随机源。</summary>
        public ClueGenerator(AuctionClueCatalog catalog, ClueDrawSettings settings, ClueResolver resolver, System.Random random)
        {
            this.catalog = catalog;
            this.settings = settings;
            this.resolver = resolver;
            this.random = random;
        }

        /// <summary>每局从负一开始编号，避开调试发放的正编号。</summary>
        public void Reset() => nextId = -1;

        /// <summary>同一批各席共用预留集合，未购买的候选下轮可以重新入池。</summary>
        public IEnumerable<ClueEntry> Draw(AuctionClueChannel channel, int audience, BoardDisclosure state,
            HashSet<string> used, HashSet<string> reserved, int minLevel)
        {
            var pools = Enumerable.Range(0, 6).Select(_ => new List<AuctionClueCatalog.Entry>()).ToArray();
            foreach (var rule in catalog.Entries)
                if (rule != null && rule.Level >= minLevel && rule.Level <= 6 && rule.HasValidRule && rule.Channels.HasFlag(channel))
                    pools[rule.Level - 1].Add(rule);

            while (true)
            {
                int index = PickLevel(pools, channel);
                if (index < 0) yield break;
                var pool = pools[index];
                // 抽中星级后在该池内无放回试算，只有整池不可用时才重抽星级。
                while (pool.Count > 0)
                {
                    int pick = random.Next(pool.Count);
                    var rule = pool[pick];
                    pool[pick] = pool[pool.Count - 1];
                    pool.RemoveAt(pool.Count - 1);
                    string json = JsonUtility.ToJson(rule);
                    if (used.Contains(json) || reserved.Contains(json) ||
                        !resolver.TryResolve(state.Board, rule, id => state.GetKnownFields(audience, id), out var result))
                        continue;
                    // 逐件线索至少新增一个可见字段，统计值为零仍有效。
                    var fields = result.Effects & ClueResult.ItemFields;
                    if (fields == result.Effects && result.ItemIds.All(id => (fields & ~state.GetKnownFields(audience, id)) == 0))
                        continue;
                    reserved.Add(json);
                    while (state.TryGetGrant(nextId, out _)) nextId--;
                    yield return new ClueEntry(nextId--, audience, json, result);
                    break;
                }
            }
        }

        /// <summary>仅在尚有候选的星级间分配权重，未绑定配置的工具按剩余规则数抽取。</summary>
        private int PickLevel(List<AuctionClueCatalog.Entry>[] pools, AuctionClueChannel channel)
        {
            long total = 0;
            int choice = -1;
            for (int i = 0; i < pools.Length; i++)
            {
                if (pools[i].Count == 0) continue;
                int weight = settings != null ? settings.Weight(channel, i + 1) : pools[i].Count;
                if (weight <= 0) continue;
                total += weight;
                if (random.NextDouble() * total < weight) choice = i;
            }
            return choice;
        }
    }
}
