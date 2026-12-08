using System;
using System.Collections.Generic;
using System.Linq;
using BoardGames.Core;

namespace BoardGames.GhostLantern
{
    /// <summary>
    /// CPU。見えている情報(LanternPlayerView)だけで考える(ずるはしない)。
    /// ほかの人の山の 1 枚ごとの「おばけの危なさ」を、その人がこのラウンドで宣言したか・残りのタイルの数から見積もり、
    /// 目標のあかりに届く見込みで宣言・せり上げ・めくる山を決める。CPU ごとに、ブラフの多さと強気さが違う。
    /// </summary>
    public sealed class LanternCpu : ICpuPlayer<LanternPlayerView, LanternMove>
    {
        /// <summary>おばけでないタイル 1 枚の、あかりの見込み(ちょうちん 3 枚とかぼちゃ 1 枚の平均)。</summary>
        const double LightsPerSafeTile = 1.25;

        // 乱数
        readonly Random _rng;
        /// <summary>おばけを伏せる割合。</summary>
        readonly double _bluff;
        /// <summary>挑戦してよい成功の見込みの下限(低いほど強気)。</summary>
        readonly double _nerve;
        /// <summary>見積もりのぶれ(やさしいほど大きい)。</summary>
        readonly double _noise;
        /// <summary>だれが宣言したかを読みに使うか(やさしいは使わず、めくる山も適当に選ぶ)。</summary>
        readonly bool _reads;

        /// <param name="level">強さ 1 = やさしい、2 = ふつう、3 = つよい。</param>
        public LanternCpu(Random rng, int level = 2)
        {
            _rng = rng ?? new Random();
            _bluff = 0.25 + _rng.NextDouble() * 0.25;
            _nerve = (level >= 3 ? 0.24 : 0.30) + _rng.NextDouble() * 0.14;
            _noise = level <= 1 ? 0.25 : level == 2 ? 0.1 : 0.03;
            _reads = level >= 2;
        }

        public LanternMove ChooseMove(LanternPlayerView v)
        {
            var legal = v.GetLegalMoves();
            if (legal.Count == 0) throw new InvalidOperationException("no legal moves");
            switch (v.Phase)
            {
                case LanternPhase.Setup: return ChoosePlace(v);
                case LanternPhase.Stack: return ChooseStack(v);
                case LanternPhase.Bid: return ChooseBid(v);
                case LanternPhase.Reveal: return ChooseFlip(v, legal);
                case LanternPhase.Discard: return ChooseDiscard(v);
                default: return legal[0];
            }
        }

        // ---------- 伏せる・積む ----------

        // 伏せるタイル: ときどきおばけ(山にまだないときだけ)、ときどきかぼちゃ、ふだんはちょうちん
        LanternMove ChoosePlace(LanternPlayerView v)
        {
            var hand = v.MyHand;
            bool hasGhost = hand.Contains((int)Tile.Ghost);
            bool stackHasGhost = MyStackHasGhost(v);
            if (hasGhost && (hand.Count == 1 || (!stackHasGhost && _rng.NextDouble() < _bluff))) return LanternMove.Place((int)Tile.Ghost);
            if (hand.Contains((int)Tile.Pumpkin) && (!hand.Contains((int)Tile.Lamp) || _rng.NextDouble() < 0.3))
                return LanternMove.Place((int)Tile.Pumpkin);
            if (hand.Contains((int)Tile.Lamp)) return LanternMove.Place((int)Tile.Lamp);
            return LanternMove.Place(hand[0]);
        }

        // 積むか宣言するか
        LanternMove ChooseStack(LanternPlayerView v)
        {
            int total = v.TilesOnTable;
            bool clean = !MyStackHasGhost(v);
            int best = clean ? BestBid(v) : 0;
            // 手元がなければ宣言するしかない
            if (v.MyHand.Count == 0) return LanternMove.Bid(Math.Max(1, Math.Min(total, clean ? Math.Max(best, 1) : 1)));
            // 山にあかりしかなく、場がそれなりに埋まったら宣言する
            if (clean && best >= 2 && total >= v.Masked.PlayersIn + 1 && _rng.NextDouble() < 0.45)
                return LanternMove.Bid(Math.Max(1, best - (_rng.NextDouble() < 0.5 ? 1 : 0)));
            // 自分の山におばけがあるときは、低い宣言でほかの人を誘うこともある
            if (!clean && total >= v.Masked.PlayersIn + 1 && _rng.NextDouble() < 0.15)
                return LanternMove.Bid(Math.Min(total, 1 + _rng.Next(2)));
            return ChoosePlace(v);
        }

        // ---------- せり上げ ----------

        LanternMove ChooseBid(LanternPlayerView v)
        {
            int next = v.HighBid + 1;
            if (next > v.TilesOnTable) return LanternMove.Pass;
            if (MyStackHasGhost(v))
            {
                // 自分の山におばけ: ほとんどおりる。ほかの人がまだ上げそうなら、たまに 1 つだけ上げて誘う
                bool othersIn = Enumerable.Range(0, v.PlayerCount).Count(p => p != v.Viewer && v.IsIn(p) && !v.HasPassed(p)) >= 2;
                return othersIn && next <= 3 && _rng.NextDouble() < 0.12 ? LanternMove.Bid(next) : LanternMove.Pass;
            }
            int best = BestBid(v);
            if (next > best) return LanternMove.Pass;
            // 見込みに余裕があれば、ときどき 2 つ上げる
            if (next + 1 <= best && next + 1 <= v.TilesOnTable && _rng.NextDouble() < 0.25) return LanternMove.Bid(next + 1);
            return LanternMove.Bid(next);
        }

        /// <summary>成功の見込みが下限以上になる、いちばん大きい宣言(届かなければ 0)。</summary>
        int BestBid(LanternPlayerView v)
        {
            int best = 0;
            for (int b = 1; b <= v.TilesOnTable; b++)
                if (SuccessChance(v, b) + (_rng.NextDouble() * 2 - 1) * _noise >= _nerve) best = b;
            return best;
        }

        /// <summary>宣言 bid で自分が挑戦したときの成功の見込み(自分の山はあかりだけとして数える)。</summary>
        double SuccessChance(LanternPlayerView v, int bid)
        {
            int own = 0;
            foreach (int t in MyStackTiles(v)) own += LanternLogic.LightsOf(t);
            double need = bid - own;
            if (need <= 0) return 1;
            // めくれるタイルを危なくない順に並べ、必要な枚数だけめくれる見込み
            var risks = new List<double>();
            for (int p = 0; p < v.PlayerCount; p++)
            {
                if (p == v.Viewer) continue;
                int k = v.Stack(p).Count;
                for (int i = 0; i < k; i++) risks.Add(TileRisk(v, p, i));
            }
            risks.Sort();
            int flips = (int)Math.Ceiling(need / LightsPerSafeTile);
            if (flips > risks.Count) return 0;
            double survive = 1;
            for (int i = 0; i < flips; i++) survive *= 1 - risks[i];
            return survive;
        }

        /// <summary>p の山の上から depth 枚目がおばけである見込み。</summary>
        double TileRisk(LanternPlayerView v, int p, int depth)
        {
            // このラウンドで宣言した人は、自分の山にあかりしかないことが多い
            double r = !_reads ? 0.2 : BidThisRound(v, p) ? 0.1 : 0.24;
            // タイルが少ない人は、もうおばけを失っているかもしれない
            if (v.TileCount(p) < LanternLogic.TilesPerPlayer) r *= 0.85;
            // 山の下ほど(全部で 1 枚しかないおばけなので)少しずつ危なくなる
            return Math.Min(0.6, r * (1 + 0.15 * depth));
        }

        // ---------- めくる ----------

        // 危なさの低い山のいちばん上から
        LanternMove ChooseFlip(LanternPlayerView v, IReadOnlyList<LanternMove> legal)
        {
            if (!_reads) return legal[_rng.Next(legal.Count)];
            double bestRisk = double.MaxValue;
            var choices = new List<LanternMove>();
            foreach (var m in legal)
            {
                double r = TileRisk(v, m.A, v.Revealed(m.A)) + _rng.NextDouble() * _noise * 0.5;
                if (r < bestRisk - 1e-9)
                {
                    bestRisk = r;
                    choices.Clear();
                }
                if (r <= bestRisk + 1e-9) choices.Add(m);
            }
            return choices[_rng.Next(choices.Count)];
        }

        // ---------- 捨てる ----------

        // おばけは「おどかし」で★をくれるので最後まで残す。ちょうちん → かぼちゃ → おばけ の順に捨てる
        LanternMove ChooseDiscard(LanternPlayerView v)
        {
            foreach (var t in new[] { Tile.Lamp, Tile.Pumpkin, Tile.Ghost })
                if (v.MyHand.Contains((int)t)) return LanternMove.Discard((int)t);
            return LanternMove.Discard(v.MyHand[0]);
        }

        // ---------- 内部 ----------

        // 自分の山のタイル（自分には見えている）
        static IReadOnlyList<int> MyStackTiles(LanternPlayerView v) => v.Stack(v.Viewer);

        // 自分の山におばけがあるか
        static bool MyStackHasGhost(LanternPlayerView v) => MyStackTiles(v).Contains((int)Tile.Ghost);

        // p がこのラウンドで宣言したか（最後のラウンド開始より後の出来事を見る）
        static bool BidThisRound(LanternPlayerView v, int p)
        {
            for (int i = v.Events.Count - 1; i >= 0; i--)
            {
                var e = v.Events[i];
                if (e.Kind == EventKind.RoundStart) return false;
                if (e.Kind == EventKind.Bid && e.Player == p) return true;
            }
            return false;
        }
    }
}
