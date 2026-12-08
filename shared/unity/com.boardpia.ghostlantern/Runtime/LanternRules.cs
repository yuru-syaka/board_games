using System;
using System.Collections.Generic;
using System.Linq;
using BoardGames.Core;

namespace BoardGames.GhostLantern
{
    /// <summary>
    /// ゴースト・ランタンのルール(docs/games/ghostlantern.md)。
    /// 最初の 1 枚は、残っている人がラウンドを始める人から順に 1 人ずつ伏せる(中身はだれにも見えない)。
    /// 挑戦が始まると、自分の山は自動でめくり、そのあとは挑戦者がめくる山を 1 枚ずつ選ぶ。
    /// </summary>
    public sealed class LanternRules : IGameRules<LanternState, LanternMove>
    {
        // 今の段階で手番の人が指せる手
        public IReadOnlyList<LanternMove> GetLegalMoves(LanternState s)
        {
            var moves = new List<LanternMove>();
            if (s.Result.IsOver || s.CurrentPlayer < 0) return moves;
            var p = s.Players[s.CurrentPlayer];
            switch (s.Phase)
            {
                // 伏せる: 手元にある種類のタイル
                case LanternPhase.Setup:
                    foreach (int t in p.Hand.Distinct().OrderBy(t => t)) moves.Add(LanternMove.Place(t));
                    break;
                // 積むか、1 〜 場の枚数で宣言する
                case LanternPhase.Stack:
                    foreach (int t in p.Hand.Distinct().OrderBy(t => t)) moves.Add(LanternMove.Place(t));
                    for (int n = 1; n <= s.TilesOnTable; n++) moves.Add(LanternMove.Bid(n));
                    break;
                // 上げるか、おりる
                case LanternPhase.Bid:
                    for (int n = s.HighBid + 1; n <= s.TilesOnTable; n++) moves.Add(LanternMove.Bid(n));
                    moves.Add(LanternMove.Pass);
                    break;
                // まだめくれる、ほかの人の山
                case LanternPhase.Reveal:
                    for (int o = 0; o < s.PlayerCount; o++)
                        if (CanFlip(s, o)) moves.Add(LanternMove.Flip(o));
                    break;
                // 捨てるタイル
                case LanternPhase.Discard:
                    foreach (int t in p.Hand.Distinct().OrderBy(t => t)) moves.Add(LanternMove.Discard(t));
                    break;
            }
            return moves;
        }

        // 段階と手の種類が合い、値が範囲内なら合法
        public bool IsLegal(LanternState s, LanternMove m)
        {
            if (s.Result.IsOver || s.CurrentPlayer < 0) return false;
            var p = s.Players[s.CurrentPlayer];
            switch (m.Kind)
            {
                case MoveKind.Place:
                    return (s.Phase == LanternPhase.Setup || s.Phase == LanternPhase.Stack) && LanternLogic.IsTile(m.A) && p.Hand.Contains(m.A);
                case MoveKind.Bid:
                    if (s.Phase == LanternPhase.Stack) return m.A >= 1 && m.A <= s.TilesOnTable;
                    return s.Phase == LanternPhase.Bid && m.A > s.HighBid && m.A <= s.TilesOnTable;
                case MoveKind.Pass:
                    return s.Phase == LanternPhase.Bid && m.A == -1;
                case MoveKind.Flip:
                    return s.Phase == LanternPhase.Reveal && CanFlip(s, m.A);
                case MoveKind.Discard:
                    return s.Phase == LanternPhase.Discard && LanternLogic.IsTile(m.A) && p.Hand.Contains(m.A);
                default:
                    return false;
            }
        }

        // 結果は局面が持っている
        public GameResult GetResult(LanternState s) => s.Result;

        public LanternState ApplyMove(LanternState state, LanternMove m)
        {
            if (!IsLegal(state, m)) throw new ArgumentException($"Illegal move: {m}");
            var s = state.Clone();
            int seat = s.CurrentPlayer;
            var p = s.Players[seat];
            s.Ply++;
            switch (m.Kind)
            {
                case MoveKind.Place:
                    p.Hand.Remove(m.A);
                    p.Stack.Add(m.A);
                    s.AddEvent(EventKind.Placed, seat, amount: p.Stack.Count);
                    if (s.Phase == LanternPhase.Setup)
                    {
                        // 全員が伏せたら、始める人から積む・宣言する
                        p.Decided = true;
                        s.CurrentPlayer = NextToDecide(s);
                        if (s.CurrentPlayer < 0)
                        {
                            foreach (var x in s.Players) x.Decided = false;
                            s.Phase = LanternPhase.Stack;
                            s.CurrentPlayer = s.StartPlayer;
                        }
                    }
                    else s.CurrentPlayer = NextIn(s, seat);
                    break;

                case MoveKind.Bid:
                    if (s.Phase == LanternPhase.Stack)
                    {
                        s.Phase = LanternPhase.Bid;
                        foreach (var x in s.Players) x.Passed = false;
                    }
                    s.HighBid = m.A;
                    s.HighBidder = seat;
                    s.AddEvent(EventKind.Bid, seat, amount: m.A);
                    // 場の枚数まで上げたら、ほかの人はもう上げられない
                    if (m.A == s.TilesOnTable) StartChallenge(s);
                    else s.CurrentPlayer = NextBidder(s, seat);
                    break;

                case MoveKind.Pass:
                    p.Passed = true;
                    s.AddEvent(EventKind.Passed, seat);
                    s.CurrentPlayer = NextBidder(s, seat);
                    if (s.CurrentPlayer == s.HighBidder) StartChallenge(s);
                    break;

                case MoveKind.Flip:
                    FlipTop(s, m.A);
                    break;

                case MoveKind.Discard:
                    p.Hand.Remove(m.A);
                    LoseTile(s, seat);
                    if (!s.Result.IsOver) NextRound(s, seat);
                    break;
            }
            return s;
        }

        // ---------- 対局とラウンドの始まり ----------

        // 対局の始まり: 全員にタイルを配り、ランダムな人から 1 ラウンド目を始める
        public static void Begin(LanternState s)
        {
            foreach (var p in s.Players) p.Hand.AddRange(LanternLogic.StartingTiles());
            StartRound(s, 1, new Random(s.Seed).Next(s.PlayerCount));
        }

        // ラウンドの始まり: 宣言とめくった記録を消し、最初の 1 枚を伏せる段階へ
        static void StartRound(LanternState s, int round, int start)
        {
            s.Round = round;
            s.Phase = LanternPhase.Setup;
            s.StartPlayer = start;
            s.HighBid = 0;
            s.HighBidder = -1;
            s.Lights = 0;
            foreach (var p in s.Players)
            {
                p.Passed = false;
                p.Decided = !p.IsIn;
            }
            s.AddEvent(EventKind.RoundStart, start, amount: round);
            s.CurrentPlayer = NextToDecide(s);
        }

        // 次のラウンドへ。start が脱落していれば、その次の残っている人から
        static void NextRound(LanternState s, int start)
        {
            if (!s.Players[start].IsIn) start = NextIn(s, start);
            if (s.Round >= LanternLogic.MaxRounds)
            {
                FinishByRanking(s);
                return;
            }
            StartRound(s, s.Round + 1, start);
        }

        // ---------- 手番の順 ----------

        // 始める人から順に、まだ伏せていない残っている人（全員伏せたら -1）
        static int NextToDecide(LanternState s)
        {
            for (int k = 0; k < s.PlayerCount; k++)
            {
                int i = (s.StartPlayer + k) % s.PlayerCount;
                if (s.Players[i].IsIn && !s.Players[i].Decided) return i;
            }
            return -1;
        }

        // seat の次の、残っている人
        static int NextIn(LanternState s, int seat)
        {
            for (int k = 1; k <= s.PlayerCount; k++)
            {
                int i = (seat + k) % s.PlayerCount;
                if (s.Players[i].IsIn) return i;
            }
            return seat;
        }

        // seat の次の、まだおりていない残っている人
        static int NextBidder(LanternState s, int seat)
        {
            for (int k = 1; k <= s.PlayerCount; k++)
            {
                int i = (seat + k) % s.PlayerCount;
                if (s.Players[i].IsIn && !s.Players[i].Passed) return i;
            }
            return seat;
        }

        // ---------- 挑戦 ----------

        // ほかの人の山で、まだめくっていないタイルがあるか
        static bool CanFlip(LanternState s, int owner) =>
            owner >= 0 && owner < s.PlayerCount && owner != s.HighBidder && s.Players[owner].Stack.Count > s.Players[owner].Revealed;

        // 挑戦の始まり: 挑戦者の山を上から全部めくる
        static void StartChallenge(LanternState s)
        {
            int ch = s.HighBidder;
            s.Phase = LanternPhase.Reveal;
            s.CurrentPlayer = ch;
            s.Lights = 0;
            s.AddEvent(EventKind.Challenge, ch, amount: s.HighBid);
            var own = s.Players[ch];
            while (own.Revealed < own.Stack.Count && s.Phase == LanternPhase.Reveal) FlipTop(s, ch);
        }

        // owner の山のいちばん上(まだめくっていないもの)をめくる
        static void FlipTop(LanternState s, int owner)
        {
            var o = s.Players[owner];
            int tile = o.Stack[o.Stack.Count - 1 - o.Revealed];
            o.Revealed++;
            s.Lights += LanternLogic.LightsOf(tile);
            s.AddEvent(EventKind.Flipped, s.HighBidder, tile, owner, s.Lights);
            if (tile == (int)Tile.Ghost) Fail(s, owner);
            else if (s.Lights >= s.HighBid) Succeed(s);
        }

        // 成功: ★を足し、勝ちでなければ挑戦者から次のラウンド
        static void Succeed(LanternState s)
        {
            int ch = s.HighBidder;
            var p = s.Players[ch];
            p.Stars += LanternLogic.SuccessStars;
            s.AddEvent(EventKind.Success, ch, amount: p.Stars);
            ReturnStacks(s);
            if (p.Stars >= LanternLogic.StarsToWin) FinishWith(s, ch);
            else NextRound(s, ch);
        }

        // 失敗: ほかの人のおばけなら持ち主に★、挑戦者はタイルを 1 枚失う
        static void Fail(LanternState s, int owner)
        {
            int ch = s.HighBidder;
            ReturnStacks(s);
            if (owner == ch)
            {
                // 自分のおばけ: 捨てるタイルを自分で選ぶ
                s.Phase = LanternPhase.Discard;
                s.CurrentPlayer = ch;
                return;
            }
            var o = s.Players[owner];
            o.Stars += LanternLogic.ScareStars;
            s.AddEvent(EventKind.Scared, owner, amount: ch, amount2: o.Stars);
            if (o.Stars >= LanternLogic.StarsToWin)
            {
                FinishWith(s, owner);
                return;
            }
            // ほかの人のおばけ: ランダムに 1 枚(何を失ったかは本人にしか見えない)
            var hand = s.Players[ch].Hand;
            var rng = new Random(unchecked(s.Seed * 7919 + s.Round * 104729 + 13));
            hand.RemoveAt(rng.Next(hand.Count));
            LoseTile(s, ch);
            if (!s.Result.IsOver) NextRound(s, owner);
        }

        // タイルを失ったことを知らせ、0 枚なら脱落。残りが 1 人ならその人の勝ち
        static void LoseTile(LanternState s, int seat)
        {
            var p = s.Players[seat];
            s.AddEvent(EventKind.Lost, seat, amount: p.TileCount);
            if (p.TileCount > 0) return;
            p.OutRound = s.Round;
            s.AddEvent(EventKind.Out, seat);
            if (s.PlayersIn == 1) FinishWith(s, Array.FindIndex(s.Players, x => x.IsIn));
        }

        // 全員の山を手元に戻す
        static void ReturnStacks(LanternState s)
        {
            foreach (var p in s.Players)
            {
                p.Hand.AddRange(p.Stack);
                p.Hand.Sort();
                p.Stack.Clear();
                p.Revealed = 0;
            }
        }

        // ---------- 対局の終わり ----------

        // winner の勝ちで終わる
        static void FinishWith(LanternState s, int winner)
        {
            s.Phase = LanternPhase.Over;
            s.CurrentPlayer = -1;
            s.Result = GameResult.WinFor(winner);
            s.AddEvent(EventKind.GameEnd, winner);
        }

        // ラウンドの上限: 1 位が 1 人ならその人の勝ち、並んだら引き分け
        static void FinishByRanking(LanternState s)
        {
            s.Phase = LanternPhase.Over;
            s.CurrentPlayer = -1;
            var ranks = Ranking(s);
            var top = Enumerable.Range(0, s.PlayerCount).Where(i => ranks[i] == 0).ToList();
            s.Result = top.Count == 1 ? GameResult.WinFor(top[0]) : GameResult.Draw;
            s.AddEvent(EventKind.GameEnd, s.Result.Winner);
        }

        /// <summary>
        /// 席ごとの順位(0 = 1 位)。残っている人が上で、★の多い順、同じならタイルの多い順。
        /// 脱落した人は、あとまで残った人ほど上。勝った人はいつも 1 位。
        /// </summary>
        public static int[] Ranking(LanternState s)
        {
            var ranks = new int[s.PlayerCount];
            for (int i = 0; i < s.PlayerCount; i++)
                ranks[i] = Enumerable.Range(0, s.PlayerCount).Count(o => Better(s, o, i));
            return ranks;
        }

        // a が b より上か
        static bool Better(LanternState s, int a, int b)
        {
            if (a == b) return false;
            if (s.Result.Status == GameStatus.Win)
            {
                if (a == s.Result.Winner) return true;
                if (b == s.Result.Winner) return false;
            }
            return Compare(s.Players[a], s.Players[b]) > 0;
        }

        // 残っているか → ★ → タイルの数（脱落した人どうしは、あとまで残った方が上）
        static int Compare(LanternPlayer a, LanternPlayer b)
        {
            if (a.IsIn != b.IsIn) return a.IsIn ? 1 : -1;
            if (!a.IsIn) return a.OutRound.CompareTo(b.OutRound);
            if (a.Stars != b.Stars) return a.Stars.CompareTo(b.Stars);
            return a.TileCount.CompareTo(b.TileCount);
        }
    }

    // 対局の準備
    public static class LanternSetup
    {
        // 種 seed で、playerCount 人の対局を始める
        public static LanternState Create(int playerCount, int seed)
        {
            if (!LanternLogic.IsValidPlayerCount(playerCount)) throw new ArgumentOutOfRangeException(nameof(playerCount));
            var s = new LanternState(playerCount) { Seed = seed };
            LanternRules.Begin(s);
            return s;
        }

        // 乱数で種を決めて始める
        public static LanternState CreateRandom(Random rng, int playerCount) => Create(playerCount, (rng ?? new Random()).Next());
    }
}
