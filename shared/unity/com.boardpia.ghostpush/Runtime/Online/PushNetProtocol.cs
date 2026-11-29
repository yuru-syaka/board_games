using System;
using System.Globalization;
using System.Text;
using BoardGames.Core;

namespace BoardGames.GhostPush.Online
{
    public enum NetMessageKind
    {
        Invalid,
        /// <summary>サーバー(ホスト) → プレイヤー: 局面。</summary>
        Snapshot,
        /// <summary>プレイヤー → サーバー(ホスト): 指したい手。</summary>
        Move,
        /// <summary>双方向: もう一度対戦したい。</summary>
        Rematch,
    }

    /// <summary>
    /// 通信メッセージの文字列化。形式は "種類|版|本体"。隠す情報はないので、局面はそのまま送る。
    /// Snapshot: S|1|viewer|current|first|ply|status|winner|reason|lost0,lost1|hole|cells|lastMove|fallen|backKey
    ///   cells    = 25 マスを 1 文字ずつ(Cell の数値 0〜4)
    ///   lastMove = "-" または "kind,from,dir"
    ///   fallen   = 直前の手で落ちたおばけ(Cell の数値。落ちなければ 0)
    ///   backKey  = 直前の手の前の局面の鍵(cells と同じ 25 文字 ＋ ":" ＋ 墓穴。最初の局面では "-")
    /// Move:     M|1|kind,from,dir
    /// Rematch:  R|1
    /// </summary>
    public static class PushNetProtocol
    {
        public const int Version = 1;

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

        public static string EncodeSnapshot(MatchSnapshot s)
        {
            var st = s.State;
            var sb = new StringBuilder(120);
            sb.Append("S|").Append(Version)
                .Append('|').Append(s.Viewer)
                .Append('|').Append(st.CurrentPlayer)
                .Append('|').Append(st.FirstPlayer)
                .Append('|').Append(st.Ply)
                .Append('|').Append((int)st.Result.Status)
                .Append('|').Append(st.Result.Winner)
                .Append('|').Append((int)st.EndReason)
                .Append('|').Append(st.LostOf(0)).Append(',').Append(st.LostOf(1))
                .Append('|').Append(st.Hole)
                .Append('|');
            for (int i = 0; i < PushBoard.CellCount; i++) sb.Append((char)('0' + (int)st.Cells[i]));
            sb.Append('|').Append(st.LastMove.HasValue ? EncodeMoveBody(st.LastMove.Value) : "-")
                .Append('|').Append((int)st.LastFallen)
                .Append('|').Append(st.BackKey.Length > 0 ? st.BackKey : "-");
            return sb.ToString();
        }

        public static bool TryDecodeSnapshot(string message, out MatchSnapshot snapshot)
        {
            snapshot = null;
            if (KindOf(message) != NetMessageKind.Snapshot) return false;
            var p = message.Split('|');
            if (p.Length != 15) return false;
            if (!Int(p[2], out int viewer) || !Int(p[3], out int current) || !Int(p[4], out int first) || !Int(p[5], out int ply) ||
                !Int(p[6], out int status) || !Int(p[7], out int winner) || !Int(p[8], out int reason) || !Int(p[10], out int hole) ||
                !Int(p[13], out int fallen))
                return false;
            if (!IsPlayer(viewer) || !IsPlayer(current) || !IsPlayer(first) || ply < 0 || ply > PushBoard.MaxPlies) return false;
            if (!Enum.IsDefined(typeof(GameStatus), status) || !Enum.IsDefined(typeof(EndReason), reason) ||
                !Enum.IsDefined(typeof(Cell), fallen) || !PushBoard.IsCell(hole))
                return false;

            var lostParts = p[9].Split(',');
            if (lostParts.Length != 2) return false;
            var lost = new int[2];
            for (int i = 0; i < 2; i++)
                if (!Int(lostParts[i], out lost[i]) || lost[i] < 0 || lost[i] > PushBoard.GhostsPerPlayer) return false;

            if (!TryDecodeCells(p[11], out var cells) || cells[hole] != Cell.Empty) return false;

            PushMove? lastMove = null;
            if (p[12] != "-")
            {
                if (!TryDecodeMoveBody(p[12], out var m)) return false;
                lastMove = m;
            }

            string backKey = "";
            if (p[14] != "-")
            {
                var k = p[14].Split(':');
                if (k.Length != 2 || !TryDecodeCells(k[0], out _) || !Int(k[1], out int bh) || !PushBoard.IsCell(bh)) return false;
                backKey = p[14];
            }

            GameResult result;
            switch ((GameStatus)status)
            {
                case GameStatus.Win:
                    if (!IsPlayer(winner)) return false;
                    result = GameResult.WinFor(winner);
                    break;
                case GameStatus.Draw:
                    result = GameResult.Draw;
                    break;
                default:
                    result = GameResult.Ongoing;
                    break;
            }

            var state = new PushState(cells, hole, lost, first, current, ply, result, (EndReason)reason, lastMove, (Cell)fallen, backKey);
            snapshot = new MatchSnapshot(state, viewer);
            return true;
        }

        // ---------- Move ----------

        public static string EncodeMove(PushMove m) => $"M|{Version}|{EncodeMoveBody(m)}";

        public static bool TryDecodeMove(string message, out PushMove move)
        {
            move = default;
            if (KindOf(message) != NetMessageKind.Move) return false;
            var p = message.Split('|');
            return p.Length == 3 && TryDecodeMoveBody(p[2], out move);
        }

        // ---------- Rematch ----------

        public static string EncodeRematch() => $"R|{Version}";

        // ---------- 内部 ----------

        static string EncodeMoveBody(PushMove m) => string.Join(",", (int)m.Kind, m.From, (int)m.Dir);

        static bool TryDecodeMoveBody(string body, out PushMove move)
        {
            move = default;
            var f = body.Split(',');
            if (f.Length != 3 || !Int(f[0], out int kind) || !Int(f[1], out int from) || !Int(f[2], out int dir)) return false;
            if (!Enum.IsDefined(typeof(MoveKind), kind) || !PushBoard.IsCell(from) || !Enum.IsDefined(typeof(Dir), dir)) return false;
            move = new PushMove((MoveKind)kind, from, (Dir)dir);
            return true;
        }

        static bool TryDecodeCells(string s, out Cell[] cells)
        {
            cells = null;
            if (s == null || s.Length != PushBoard.CellCount) return false;
            var a = new Cell[PushBoard.CellCount];
            int[] count = new int[5];
            for (int i = 0; i < a.Length; i++)
            {
                int v = s[i] - '0';
                if (v < 0 || v > 4) return false;
                a[i] = (Cell)v;
                count[v]++;
            }
            if (count[(int)Cell.Boss0] > 1 || count[(int)Cell.Boss1] > 1) return false;
            if (count[1] + count[2] > PushBoard.GhostsPerPlayer || count[3] + count[4] > PushBoard.GhostsPerPlayer) return false;
            cells = a;
            return true;
        }

        static bool Int(string s, out int value) =>
            int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);

        static bool IsPlayer(int p) => p == 0 || p == 1;
    }
}
