using System;

namespace BoardGames.CenturyGhost.Online
{
    /// <summary>
    /// 対戦相手との文字列メッセージのやり取りだけを表す。Photon などの具体的な通信はこれを実装する。
    /// 送ったメッセージは相手にだけ、順序どおり確実に届くことを前提とする。
    /// </summary>
    public interface IMatchTransport
    {
        // メッセージを 1 通送る
        void Send(string message);
        // メッセージが届いたとき
        event Action<string> MessageReceived;
    }
}
