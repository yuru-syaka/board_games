using System;
using System.Collections.Generic;
using BoardGames.Core;

namespace BoardGames.GhostPush
{
    /// <summary>
    /// CPU。アルファベータ法で Depth 手先まで読む。読みの中では「すぐ戻す手の禁止」は見ない(最初の 1 手だけ守る)。
    /// 評価: 失ったおばけの差、親分の安全(盤の端・墓穴の隣・押し出されそうな並び)、おばけが真ん中に寄っているか。
    /// 同じくらいの手からは乱数で選ぶので、毎回同じ対局にはならない。
    /// </summary>
    public sealed class PushCpu : ICpuPlayer<PushState, PushMove>
    {
        // ふつうの強さで読む手数と、勝ちの点数
        public const int DefaultDepth = 3;
        const int Win = 100000;

        // 乱数、読む手数、点に足すゆらぎの大きさ
        readonly Random _rng;
        readonly int _depth;
        readonly double _noise;

        // 読む手数は 1 以上
        public PushCpu(Random rng, int depth = DefaultDepth, double noise = 6)
        {
            _rng = rng ?? new Random();
            _depth = Math.Max(1, depth);
            _noise = noise;
        }

        public PushMove ChooseMove(PushState state)
        {
            int me = state.CurrentPlayer;
            // すぐ戻す手の禁止を守った合法手だけから選ぶ
            var moves = state.GetLegalMoves(me);
            if (moves.Count == 0) throw new InvalidOperationException("no legal moves");

            var lost = state.CopyLost();
            double best = double.NegativeInfinity;
            var bestMoves = new List<PushMove>();
            // 1 手ずつ試し、決着するならその点、しなければ相手の番から先を読む
            foreach (var m in Order(state.Cells, state.Hole, moves))
            {
                PushBoard.TrySimulate(state.Cells, state.Hole, m, out var o);
                var l2 = Fall(lost, o.Fallen, out bool over);
                double score = over ? Terminal(o.Fallen, me, 0) : -Search(o.Cells, o.Hole, l2, 1 - me, _depth - 1, -Win * 2, Win * 2, 1);
                score += (_rng.NextDouble() - 0.5) * _noise;
                // 一番点の高い手を集め、その中からランダムに選ぶ
                if (score > best + 0.0001)
                {
                    best = score;
                    bestMoves.Clear();
                    bestMoves.Add(m);
                }
                else if (Math.Abs(score - best) <= 0.0001) bestMoves.Add(m);
            }
            return bestMoves[_rng.Next(bestMoves.Count)];
        }

        // player の番から depth 手先まで読んだ点（相手の点を裏返して比べる）
        double Search(Cell[] cells, int hole, int[] lost, int player, int depth, double alpha, double beta, int ply)
        {
            if (depth <= 0) return Evaluate(cells, hole, lost, player);
            var moves = Generate(cells, hole, player);
            if (moves.Count == 0) return -Win + ply;
            double best = double.NegativeInfinity;
            foreach (var m in Order(cells, hole, moves))
            {
                PushBoard.TrySimulate(cells, hole, m, out var o);
                var l2 = Fall(lost, o.Fallen, out bool over);
                double score = over ? Terminal(o.Fallen, player, ply) : -Search(o.Cells, o.Hole, l2, 1 - player, depth - 1, -beta, -alpha, ply + 1);
                if (score > best) best = score;
                if (best > alpha) alpha = best;
                if (alpha >= beta) break;
            }
            return best;
        }

        /// <summary>手を指した人(player)から見た、決着の点。早く勝つほど高い。</summary>
        static double Terminal(Cell fallen, int player, int ply) =>
            PushBoard.OwnerOf(fallen) == player ? -Win + ply : Win - ply;

        // 落ちたおばけを数え、決着したかを返す
        static int[] Fall(int[] lost, Cell fallen, out bool over)
        {
            over = false;
            if (fallen == Cell.Empty) return lost;
            var l = (int[])lost.Clone();
            int owner = PushBoard.OwnerOf(fallen);
            l[owner]++;
            over = PushBoard.IsBoss(fallen) || l[owner] >= PushBoard.LossLimit;
            return l;
        }

        // player の手をすべて集める（読みの中では戻す手の禁止を見ない）
        static List<PushMove> Generate(Cell[] cells, int hole, int player)
        {
            var list = new List<PushMove>(24);
            for (int i = 0; i < PushBoard.CellCount; i++)
            {
                bool mine = PushBoard.OwnerOf(cells[i]) == player;
                if (!mine && i != hole) continue;
                for (int d = 0; d < 4; d++)
                {
                    var m = mine ? PushMove.Ghost(i, (Dir)d) : PushMove.Hole(i, (Dir)d);
                    if (PushBoard.TrySimulate(cells, hole, m, out _)) list.Add(m);
                }
            }
            return list;
        }

        /// <summary>何かを落とす手を先に読む(枝刈りが効くように)。</summary>
        static IEnumerable<PushMove> Order(IReadOnlyList<Cell> cells, int hole, List<PushMove> moves)
        {
            var falls = new List<PushMove>();
            var rest = new List<PushMove>();
            foreach (var m in moves)
            {
                PushBoard.TrySimulate(cells, hole, m, out var o);
                (o.Fallen != Cell.Empty ? falls : rest).Add(m);
            }
            falls.AddRange(rest);
            return falls;
        }

        /// <summary>player から見た局面の点。</summary>
        internal static double Evaluate(IReadOnlyList<Cell> cells, int hole, int[] lost, int player)
        {
            int opp = 1 - player;
            // 失ったおばけの差を大きく見る
            double score = (lost[opp] - lost[player]) * 400;
            // 相手のおばけが危ないほど得、自分のおばけが危ないほど損
            score += Safety(cells, hole, opp) - Safety(cells, hole, player);
            // おばけが真ん中にいるほど少し得
            for (int i = 0; i < PushBoard.CellCount; i++)
            {
                int owner = PushBoard.OwnerOf(cells[i]);
                if (owner < 0) continue;
                int x = PushBoard.X(i), y = PushBoard.Y(i);
                double center = 4 - (Math.Abs(x - 2) + Math.Abs(y - 2)); // 0〜4
                score += (owner == player ? 1 : -1) * center * 3;
            }
            return score;
        }

        /// <summary>player のおばけの危なさ(大きいほど危ない)。親分は重く見る。</summary>
        static double Safety(IReadOnlyList<Cell> cells, int hole, int player)
        {
            double danger = 0;
            for (int i = 0; i < PushBoard.CellCount; i++)
            {
                var c = cells[i];
                if (PushBoard.OwnerOf(c) != player) continue;
                double weight = PushBoard.IsBoss(c) ? 6 : 1;
                int x = PushBoard.X(i), y = PushBoard.Y(i);
                // 盤の端にいるほど危ない
                int edges = (x == 0 || x == 4 ? 1 : 0) + (y == 0 || y == 4 ? 1 : 0);
                danger += edges * 8 * weight;
                for (int d = 0; d < 4; d++)
                {
                    // 隣が墓穴なら危ない
                    int n = PushBoard.Step(i, (Dir)d);
                    if (n == hole) danger += 10 * weight;
                    // 押し出される向きの反対側に相手のおばけがいる
                    int behind = PushBoard.Step(i, PushBoard.Opposite((Dir)d));
                    bool exposed = n == PushBoard.OffBoard || n == hole;
                    if (exposed && behind != PushBoard.OffBoard && PushBoard.OwnerOf(cells[behind]) == 1 - player)
                        danger += 25 * weight;
                }
            }
            return danger;
        }
    }
}
