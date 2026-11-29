using System;
using System.Globalization;
using System.Text;
using BoardGames.Core;

namespace BoardGames.Quarto.Online
{
    // 通信メッセージの種類
    public enum NetMessageKind
    {
        // 読み取れなかったもの
        Invalid,
        /// <summary>ホスト → ゲスト: 局面。</summary>
        Snapshot,
        /// <summary>ゲスト → ホスト: 指したい手。</summary>
        Move,
        /// <summary>双方向: もう一度対戦したい。</summary>
        Rematch,
    }

    /// <summary>
    /// 通信メッセージの文字列化。形式は "種類|版|本体"。
    /// Snapshot: S|1|viewer|current|phase|hand|ply|status|winner|reason|lastMove|cells
    ///   lastMove = "-" または "kind(0=置く/1=渡す),x,y,piece"
    ///   cells    = 16 マスの駒 Id(空きは -1)を ',' 区切り(マス番号 = y * 4 + x の順)
    /// Move:     M|1|kind,x,y,piece
    /// Rematch:  R|1
    /// そろったラインは受け取った側が盤から計算し直す。
    /// </summary>
    public static class QuartoNetProtocol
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
            var sb = new StringBuilder(128);
            sb.Append("S|").Append(Version)
                .Append('|').Append(s.Viewer)
                .Append('|').Append(st.CurrentPlayer)
                .Append('|').Append((int)st.Phase)
                .Append('|').Append(st.PieceInHand)
                .Append('|').Append(st.Ply)
                .Append('|').Append((int)st.Result.Status)
                .Append('|').Append(st.Result.Winner)
                .Append('|').Append((int)st.EndReason)
                .Append('|').Append(st.LastMove.HasValue ? EncodeMoveBody(st.LastMove.Value) : "-")
                .Append('|');
            // 16 マスの駒の番号を「,」区切りで並べる
            for (int i = 0; i < st.Cells.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(st.Cells[i]);
            }
            return sb.ToString();
        }

        // 局面の文字を読み、値の範囲を確かめながら局面に戻す（おかしければ false）
        public static bool TryDecodeSnapshot(string message, out MatchSnapshot snapshot)
        {
            snapshot = null;
            if (KindOf(message) != NetMessageKind.Snapshot) return false;
            var p = message.Split('|');
            if (p.Length != 12) return false;
            if (!Int(p[2], out int viewer) || !Int(p[3], out int current) || !Int(p[4], out int phase) ||
                !Int(p[5], out int hand) || !Int(p[6], out int ply) || !Int(p[7], out int status) ||
                !Int(p[8], out int winner) || !Int(p[9], out int reason))
                return false;
            if (!IsPlayer(viewer) || !IsPlayer(current)) return false;
            if (!Enum.IsDefined(typeof(TurnPhase), phase) || !Enum.IsDefined(typeof(GameStatus), status) ||
                !Enum.IsDefined(typeof(EndReason), reason))
                return false;

            // 直前の行動（「-」ならなし）
            QuartoMove? lastMove = null;
            if (p[10] != "-")
            {
                if (!TryDecodeMoveBody(p[10], out var m)) return false;
                lastMove = m;
            }

            // 16 マスの盤を読む
            var f = p[11].Split(',');
            if (f.Length != QuartoBoard.CellCount) return false;
            var cells = new int[QuartoBoard.CellCount];
            for (int i = 0; i < cells.Length; i++)
                if (!Int(f[i], out cells[i])) return false;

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

            // 盤や結果に矛盾がないか確かめながら局面を組み立てる（そろった列は盤から求め直す）
            if (!QuartoSetup.TryRestore(cells, current, (TurnPhase)phase, hand, ply, result, (EndReason)reason, lastMove,
                    out var state))
                return false;
            snapshot = new MatchSnapshot(state, viewer);
            return true;
        }

        // ---------- Move ----------

        // 手を文字にする
        public static string EncodeMove(QuartoMove m) => $"M|{Version}|{EncodeMoveBody(m)}";

        // 手の文字を読む（形がおかしければ false）
        public static bool TryDecodeMove(string message, out QuartoMove move)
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

        // 行動の本体「種類,x,y,駒」
        static string EncodeMoveBody(QuartoMove m) =>
            string.Join(",", (int)m.Kind, m.X, m.Y, m.Piece);

        // 行動の本体を読み、置く・渡すそれぞれの形に合っているか確かめる
        static bool TryDecodeMoveBody(string body, out QuartoMove move)
        {
            move = default;
            var f = body.Split(',');
            if (f.Length != 4) return false;
            if (!Int(f[0], out int kind) || !Int(f[1], out int x) || !Int(f[2], out int y) || !Int(f[3], out int piece))
                return false;
            if (kind == (int)MoveKind.Place)
            {
                if (!QuartoBoard.InBounds(x, y) || piece != -1) return false;
                move = QuartoMove.Place(x, y);
                return true;
            }
            if (kind == (int)MoveKind.Give)
            {
                if (!QuartoPiece.IsValid(piece) || x != -1 || y != -1) return false;
                move = QuartoMove.Give(piece);
                return true;
            }
            return false;
        }

        // 数字を読む（マイナスも読む）
        static bool Int(string s, out int value) =>
            int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);

        // 席の番号として正しいか
        static bool IsPlayer(int p) => p == 0 || p == 1;
    }
}
