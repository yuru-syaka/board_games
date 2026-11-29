using System;
using System.Globalization;
using System.Text;
using BoardGames.Core;

namespace BoardGames.GhostPush.Online
{
    // 通信メッセージの種類
    public enum NetMessageKind
    {
        // 読み取れなかったもの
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
        // メッセージの形の版（形を変えたら上げる）
        public const int Version = 1;

        // 先頭の 1 文字と版から、メッセージの種類を見分ける
        public static NetMessageKind KindOf(string message)
        {
            if (string.IsNullOrEmpty(message) || message.Length < 3 || message[1] != '|') return NetMessageKind.Invalid;
            // 「|」で区切り、版が合うか確かめる
            var parts = message.Split('|');
            if (parts.Length < 2 || parts[1] != Version.ToString(CultureInfo.InvariantCulture)) return NetMessageKind.Invalid;
            // 先頭の 1 文字が種類（S=局面、M=手、R=再戦）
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
            // 25 マスを 1 文字ずつ並べる
            for (int i = 0; i < PushBoard.CellCount; i++) sb.Append((char)('0' + (int)st.Cells[i]));
            sb.Append('|').Append(st.LastMove.HasValue ? EncodeMoveBody(st.LastMove.Value) : "-")
                .Append('|').Append((int)st.LastFallen)
                .Append('|').Append(st.BackKey.Length > 0 ? st.BackKey : "-");
            return sb.ToString();
        }

        // 局面の文字を読み、値の範囲を確かめながら局面に戻す（おかしければ false）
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

            // 両者が失った数を読む
            var lostParts = p[9].Split(',');
            if (lostParts.Length != 2) return false;
            var lost = new int[2];
            for (int i = 0; i < 2; i++)
                if (!Int(lostParts[i], out lost[i]) || lost[i] < 0 || lost[i] > PushBoard.GhostsPerPlayer) return false;

            // 盤を読む（墓穴は空きマスでないとおかしい）
            if (!TryDecodeCells(p[11], out var cells) || cells[hole] != Cell.Empty) return false;

            // 直前の手（「-」ならなし）
            PushMove? lastMove = null;
            if (p[12] != "-")
            {
                if (!TryDecodeMoveBody(p[12], out var m)) return false;
                lastMove = m;
            }

            // 戻す手の禁止に使う鍵（「-」ならなし）
            string backKey = "";
            if (p[14] != "-")
            {
                var k = p[14].Split(':');
                if (k.Length != 2 || !TryDecodeCells(k[0], out _) || !Int(k[1], out int bh) || !PushBoard.IsCell(bh)) return false;
                backKey = p[14];
            }

            GameResult result;
            // 結果（勝ち・引き分け・続いている）を戻す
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

            // 局面を組み立てる
            var state = new PushState(cells, hole, lost, first, current, ply, result, (EndReason)reason, lastMove, (Cell)fallen, backKey);
            snapshot = new MatchSnapshot(state, viewer);
            return true;
        }

        // ---------- Move ----------

        // 手を文字にする
        public static string EncodeMove(PushMove m) => $"M|{Version}|{EncodeMoveBody(m)}";

        // 手の文字を読む（形がおかしければ false）
        public static bool TryDecodeMove(string message, out PushMove move)
        {
            move = default;
            if (KindOf(message) != NetMessageKind.Move) return false;
            var p = message.Split('|');
            return p.Length == 3 && TryDecodeMoveBody(p[2], out move);
        }

        // ---------- Rematch ----------

        // 再戦の希望の文字
        public static string EncodeRematch() => $"R|{Version}";

        // ---------- 内部 ----------

        // 手の本体「種類,元のマス,向き」
        static string EncodeMoveBody(PushMove m) => string.Join(",", (int)m.Kind, m.From, (int)m.Dir);

        // 手の本体を読む
        static bool TryDecodeMoveBody(string body, out PushMove move)
        {
            move = default;
            var f = body.Split(',');
            if (f.Length != 3 || !Int(f[0], out int kind) || !Int(f[1], out int from) || !Int(f[2], out int dir)) return false;
            if (!Enum.IsDefined(typeof(MoveKind), kind) || !PushBoard.IsCell(from) || !Enum.IsDefined(typeof(Dir), dir)) return false;
            move = new PushMove((MoveKind)kind, from, (Dir)dir);
            return true;
        }

        // 25 文字の盤を読む（親分は 1 体まで、おばけは 1 人 5 体まで）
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

        // 数字を読む（マイナスも読む）
        static bool Int(string s, out int value) =>
            int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);

        // 席の番号として正しいか
        static bool IsPlayer(int p) => p == 0 || p == 1;
    }
}
