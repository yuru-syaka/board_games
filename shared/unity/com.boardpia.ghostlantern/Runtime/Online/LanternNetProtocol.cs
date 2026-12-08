using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using BoardGames.Core;

namespace BoardGames.GhostLantern.Online
{
    // 通信メッセージの種類
    public enum NetMessageKind
    {
        // 読み取れなかったもの
        Invalid,
        /// <summary>サーバー → 画面: 局面(その席の視点に伏せ済み)。</summary>
        Snapshot,
        /// <summary>画面 → サーバー: 指したい手。</summary>
        Move,
        /// <summary>双方向: もう一度対戦したい。</summary>
        Rematch,
    }

    /// <summary>
    /// 通信メッセージの文字列化。形式は "種類|版|本体"。
    /// Snapshot: S|1|viewer|人数|current|round|phase|ply|status|winner|start|highBid|highBidder|lights|players|events
    ///   players = 1 人ぶん "stars:hand:stack:revealed:passed:decided:outRound" を ';'
    ///             (hand と stack は '/'。stack は下から順。ほかの人の手元と、めくられていない山は -1)
    ///   events  = "seq,kind,player,tile,amount,amount2" を ';'
    /// Move:     M|1|kind|a
    /// Rematch:  R|1
    /// </summary>
    public static class LanternNetProtocol
    {
        // メッセージの形の版（形を変えたら上げる）
        public const int Version = 1;
        // 局面のメッセージの区切りの数
        const int SnapshotFields = 16;

        // 先頭の 1 文字と版から、メッセージの種類を見分ける
        public static NetMessageKind KindOf(string message)
        {
            if (string.IsNullOrEmpty(message) || message.Length < 3 || message[1] != '|') return NetMessageKind.Invalid;
            var parts = message.Split('|');
            if (parts.Length < 2 || parts[1] != Version.ToString(CultureInfo.InvariantCulture)) return NetMessageKind.Invalid;
            switch (message[0])
            {
                case 'S': return NetMessageKind.Snapshot;
                case 'M': return NetMessageKind.Move;
                case 'R': return NetMessageKind.Rematch;
                default: return NetMessageKind.Invalid;
            }
        }

        // ---------- Snapshot ----------

        // 局面を「|」区切りの文字にする
        public static string EncodeSnapshot(MatchSnapshot snapshot)
        {
            var v = snapshot.View;
            var s = v.Masked;
            var sb = new StringBuilder(1024);
            sb.Append("S|").Append(Version)
                .Append('|').Append(v.Viewer)
                .Append('|').Append(s.PlayerCount)
                .Append('|').Append(s.CurrentPlayer)
                .Append('|').Append(s.Round)
                .Append('|').Append((int)s.Phase)
                .Append('|').Append(s.Ply)
                .Append('|').Append((int)s.Result.Status)
                .Append('|').Append(s.Result.Winner)
                .Append('|').Append(s.StartPlayer)
                .Append('|').Append(s.HighBid)
                .Append('|').Append(s.HighBidder)
                .Append('|').Append(s.Lights)
                .Append('|').Append(string.Join(";", s.Players.Select(EncodePlayer)))
                .Append('|').Append(string.Join(";", v.Events.Select(EncodeEvent)));
            return sb.ToString();
        }

        // 1 人ぶんの持ち物を「:」区切りにする
        static string EncodePlayer(LanternPlayer p) =>
            string.Join(":", I(p.Stars), Join(p.Hand, '/'), Join(p.Stack, '/'), I(p.Revealed), p.Passed ? "1" : "0",
                p.Decided ? "1" : "0", I(p.OutRound));

        // 出来事を「番号,種類,席,タイル,数,数」にする
        static string EncodeEvent(LanternEvent e) => string.Join(",", e.Seq, (int)e.Kind, e.Player, e.Tile, e.Amount, e.Amount2);

        // 局面の文字を読み、値の範囲を確かめながら局面に戻す（おかしければ false）
        public static bool TryDecodeSnapshot(string message, out MatchSnapshot snapshot)
        {
            snapshot = null;
            try
            {
                return TryDecodeSnapshotCore(message, out snapshot);
            }
            catch (Exception e) when (e is FormatException || e is ArgumentException || e is IndexOutOfRangeException ||
                                      e is OverflowException)
            {
                snapshot = null;
                return false;
            }
        }

        // 局面の文字を読む本体（形がおかしければ false）
        static bool TryDecodeSnapshotCore(string message, out MatchSnapshot snapshot)
        {
            snapshot = null;
            if (KindOf(message) != NetMessageKind.Snapshot) return false;
            var p = message.Split('|');
            if (p.Length != SnapshotFields) return false;
            if (!Int(p[2], out int viewer) || !Int(p[3], out int n) || !Int(p[4], out int current) || !Int(p[5], out int round) ||
                !Int(p[6], out int phase) || !Int(p[7], out int ply) || !Int(p[8], out int status) || !Int(p[9], out int winner) ||
                !Int(p[10], out int start) || !Int(p[11], out int highBid) || !Int(p[12], out int highBidder) || !Int(p[13], out int lights))
                return false;
            if (!LanternLogic.IsValidPlayerCount(n) || !IsPlayer(viewer, n) || !IsPlayer(start, n)) return false;
            if (current != -1 && !IsPlayer(current, n)) return false;
            if (highBidder != -1 && !IsPlayer(highBidder, n)) return false;
            int maxTiles = n * LanternLogic.TilesPerPlayer;
            if (round < 1 || round > LanternLogic.MaxRounds || ply < 0 || highBid < 0 || highBid > maxTiles || lights < 0 || lights > 2 * maxTiles)
                return false;
            if (!Enum.IsDefined(typeof(LanternPhase), phase) || !Enum.IsDefined(typeof(GameStatus), status)) return false;

            // 席ごとの持ち物を読んで、伏せ済みの局面を組み立てる
            var players = p[14].Split(';');
            if (players.Length != n) return false;
            var state = new LanternState(n)
            {
                CurrentPlayer = current,
                Round = round,
                Phase = (LanternPhase)phase,
                Ply = ply,
                StartPlayer = start,
                HighBid = highBid,
                HighBidder = highBidder,
                Lights = lights,
            };
            for (int i = 0; i < n; i++)
                if (!TryDecodePlayer(players[i], state.Players[i], i == viewer)) return false;

            switch ((GameStatus)status)
            {
                case GameStatus.Win:
                    if (!IsPlayer(winner, n)) return false;
                    state.Result = GameResult.WinFor(winner);
                    break;
                case GameStatus.Draw:
                    state.Result = GameResult.Draw;
                    break;
                default:
                    state.Result = GameResult.Ongoing;
                    break;
            }

            // 出来事の一覧を読む
            var events = new List<LanternEvent>();
            if (p[15].Length > 0)
                foreach (var e in p[15].Split(';'))
                {
                    if (!TryDecodeEvent(e, n, out var ev)) return false;
                    events.Add(ev);
                }

            snapshot = new MatchSnapshot(LanternPlayerView.FromMasked(state, viewer, events));
            return true;
        }

        // 1 人ぶんの持ち物を読む（ほかの人の手元と、めくられていない山は伏せてあるはず）
        static bool TryDecodePlayer(string body, LanternPlayer p, bool isViewer)
        {
            var f = body.Split(':');
            if (f.Length != 7) return false;
            if (!Int(f[0], out int stars) || stars < 0 || stars > LanternLogic.StarsToWin + LanternLogic.SuccessStars) return false;
            if (!Ints(f[1], '/', out var hand) || !Ints(f[2], '/', out var stack)) return false;
            if (hand.Length + stack.Length > LanternLogic.TilesPerPlayer) return false;
            if (!Int(f[3], out int revealed) || revealed < 0 || revealed > stack.Length) return false;
            if (!Bit(f[4], out bool passed) || !Bit(f[5], out bool decided) || !Int(f[6], out int outRound) || outRound < 0) return false;
            if (isViewer)
            {
                // 自分のタイルは全部見える
                if (!hand.All(LanternLogic.IsTile) || !stack.All(LanternLogic.IsTile)) return false;
            }
            else
            {
                // ほかの人の手元と、めくられていない山は届かない。めくられたものは見える
                if (hand.Any(t => t != -1)) return false;
                for (int k = 0; k < stack.Length; k++)
                {
                    bool shown = k >= stack.Length - revealed;
                    if (shown ? !LanternLogic.IsTile(stack[k]) : stack[k] != -1) return false;
                }
            }
            p.Stars = stars;
            p.Hand.AddRange(hand);
            p.Stack.AddRange(stack);
            p.Revealed = revealed;
            p.Passed = passed;
            p.Decided = decided;
            p.OutRound = outRound;
            return true;
        }

        // 出来事を読む（種類・席・タイルの範囲も確かめる）
        static bool TryDecodeEvent(string body, int n, out LanternEvent ev)
        {
            ev = default;
            var f = body.Split(',');
            if (f.Length != 6) return false;
            var x = new int[6];
            for (int i = 0; i < 6; i++)
                if (!Int(f[i], out x[i])) return false;
            if (!Enum.IsDefined(typeof(EventKind), x[1])) return false;
            if (x[2] < -1 || x[2] >= n) return false;
            if (x[3] != -1 && !LanternLogic.IsTile(x[3])) return false;
            ev = new LanternEvent(x[0], (EventKind)x[1], x[2], x[3], x[4], x[5]);
            return true;
        }

        // ---------- Move ----------

        // 手を文字にする
        public static string EncodeMove(LanternMove m) =>
            string.Format(CultureInfo.InvariantCulture, "M|{0}|{1}|{2}", Version, (int)m.Kind, m.A);

        // 手の文字を読む（形がおかしければ false）
        public static bool TryDecodeMove(string message, out LanternMove move)
        {
            move = default;
            if (KindOf(message) != NetMessageKind.Move) return false;
            var p = message.Split('|');
            if (p.Length != 4 || !Int(p[2], out int kind) || !Int(p[3], out int a)) return false;
            if (!Enum.IsDefined(typeof(MoveKind), kind)) return false;
            move = LanternMove.Create((MoveKind)kind, a);
            return true;
        }

        // ---------- Rematch ----------

        // 再戦の希望の文字
        public static string EncodeRematch() => $"R|{Version}";

        // ---------- 内部 ----------

        static string I(int x) => x.ToString(CultureInfo.InvariantCulture);

        static string Join(IEnumerable<int> values, char sep) => string.Join(sep.ToString(), values.Select(I));

        // 区切り文字で並んだ数を読む（空なら長さ 0）
        static bool Ints(string s, char sep, out int[] values)
        {
            if (s.Length == 0)
            {
                values = new int[0];
                return true;
            }
            var parts = s.Split(sep);
            values = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++)
                if (!Int(parts[i], out values[i])) return false;
            return true;
        }

        static bool Int(string s, out int value) =>
            int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);

        static bool Bit(string s, out bool value)
        {
            value = s == "1";
            return s == "0" || s == "1";
        }

        static bool IsPlayer(int p, int n) => p >= 0 && p < n;
    }
}
