using System;

namespace BoardGames.Net
{
    /// <summary>
    /// サーバーとの接続の状態。各ゲームの OnlineState と同じ並び(数値でそのまま変換できる)。
    /// </summary>
    public enum ServerState
    {
        Offline,
        Connecting,
        Lobby,
        Matching,
        InRoom,
    }

    /// <summary>
    /// 自前のオンライン対戦サーバー(wss://ws.boardgamepia.com)との接続。6 本のゲームで共通。
    /// - ロビー: 接続、ランダムマッチ、ルームコード(作る / 入る)、退出。メッセージは LobbyProtocol("@…")。
    /// - 対局中のメッセージ(局面・手・再戦)は中身を見ずに GameMessage で渡す / SendGameMessage で送る。
    /// - 何も送らないと API Gateway が 10 分で切るので、5 分おきに合図(@ping)を送る。
    /// - 対局中に通信が切れたら、自動でつなぎ直して合言葉で同じ席に戻る(ConnectionLost → Reconnected)。
    ///   合言葉はタブの中(ISessionStore)にも覚えるので、ページを再読み込みしても Connect で戻れる(IsResuming)。
    /// - 相手の通信が切れたら OpponentAway(待つ秒数)、戻ったら OpponentBack。待ち時間を過ぎたら Claim で勝ちを申請する。
    /// - 手番の残り時間は TurnTimer(手番の席, 秒)。相手の手番で時間が過ぎたら Claim で勝ちを申請する。
    /// - ログイン(ステップ 5-3): つながったら、サイトでログインしていれば ID トークンを @auth で送り、返事(@authed)を待ってから
    ///   ロビーに入る(部屋に入るときに、サーバーが席とユーザーを結びつけるため)。ログインしていない・確かめられない・
    ///   AuthTimeout 秒たっても返事がないときは、ログインしていない扱いでそのまま進む。
    ///   対局の始まりに両者の名前とレート(PlayersUpdated)、レートが動いたら新しいレートと増減(RatingChanged)が届く。
    /// 各ゲームの AwsOnlineService(View/Online/)は、これを各ゲームの IOnlineService の形に合わせるだけ。
    /// Unity に依存しない(時刻は Update の引数でもらう)ので、Unity なしでもテストできる。
    /// </summary>
    public sealed class ServerConnection : IDisposable
    {
        // 本番の対戦サーバーの住所
        public const string DefaultUrl = "wss://ws.boardgamepia.com";
        /// <summary>合図を送る間隔(秒)。API Gateway は 10 分間何も届かないと切る。</summary>
        public const double PingInterval = 300;
        /// <summary>つなぎ直しをあきらめるまでの時間(秒)。サーバーの待ち時間(90 秒)より少し長くする。</summary>
        public const double ReconnectGiveUp = 100;
        /// <summary>つなぎ直す間隔の上限(秒)。1 → 2 → 4 → 8 → 8 …</summary>
        const double MaxReconnectDelay = 8;
        /// <summary>ID トークンの受け取りと、サーバーの返事を待つ時間(秒)。過ぎたらログインしていない扱いで進む。</summary>
        public const double AuthTimeout = 5;

        // ログインの確認の進み具合（何もしていない・トークン待ち・サーバーの返事待ち）
        enum AuthStep { Idle, WaitingToken, WaitingReply }

        // 部品（通信・合言葉の保存・ID トークンの受け取り）
        readonly ITextSocket _socket;
        readonly ISessionStore _sessions;
        readonly IIdTokenSource _tokens;
        AuthStep _authStep;
        double _authDeadline;
        /// <summary>つながったが、ログインの確認が終わるまでロビーに入るのを待っているところ。</summary>
        bool _lobbyPending;
        // つなぐ先、ゲームの ID、合言葉を覚えるときの名前
        readonly string _url;
        readonly string _gameId;
        readonly string _sessionKey;
        // つながったあとに続ける操作（ランダムマッチなど）
        Action _afterConnect;
        // 今の時刻（秒）と、次に合図を送る時刻
        double _now;
        double _nextPingAt;
        // 対局に戻るための合言葉
        string _token;
        /// <summary>対局中に切れて、つなぎ直しているところ。</summary>
        bool _reconnecting;
        // 次につなぎ直す時刻、あきらめる時刻、試した回数
        double _reconnectAt;
        double _reconnectDeadline;
        int _reconnectTries;
        /// <summary>ページを開いた直後で、覚えていた合言葉で戻ろうとしているところ。</summary>
        bool _resumingSaved;

        // 今の接続の状態（画面の表示に使う）
        public ServerState State { get; private set; } = ServerState.Offline;
        /// <summary>
        /// サーバーが割り当てた席。2 人用は 0 か 1(0 = 部屋を作った・先に待っていた側)。
        /// 多人数の部屋は 0〜4 で、対局が始まるときに 0 から詰め直される(JoinedRoom がもう一度起きる)。
        /// </summary>
        public int LocalSeat { get; private set; }
        // 相手が部屋にいるか
        public bool OpponentPresent { get; private set; }
        /// <summary>ルームコード(ランダムマッチのときは null)。</summary>
        public string RoomCode { get; private set; }
        /// <summary>JoinedRoom が「再読み込み前の対局に戻った」ことで起きたときだけ true(画面はメニューを閉じて対局に戻る)。</summary>
        public bool IsResuming { get; private set; }
        /// <summary>今つなぎ直しているところか(通信が切れたあと)。</summary>
        public bool IsReconnecting => _reconnecting;
        /// <summary>このタブに、戻れるかもしれない対局の合言葉が残っているか(ページの再読み込み後)。</summary>
        public bool HasSavedSession => LobbyProtocol.IsToken(_sessions.Load(_sessionKey));
        /// <summary>この接続がログインしている人のものとして、サーバーに受け付けられたか。</summary>
        public bool SignedIn { get; private set; }
        /// <summary>自分の表示名(ログインしていない・まだ決めていなければ null)。</summary>
        public string DisplayName { get; private set; }

        // 画面に知らせる出来事
        public event Action StateChanged;
        public event Action JoinedRoom;
        public event Action OpponentJoined;
        public event Action OpponentLeft;
        /// <summary>利用者に見せるエラー・対局の打ち切り(日本語)。</summary>
        public event Action<string> Error;
        /// <summary>対局中のメッセージ(各ゲームの NetProtocol)。OnlineMatch に渡す。</summary>
        public event Action<string> GameMessage;
        /// <summary>自分の通信が切れた(つなぎ直しを始めた)。</summary>
        public event Action ConnectionLost;
        /// <summary>つなぎ直して、同じ席に戻れた(このあと今の局面が GameMessage で届く)。</summary>
        public event Action Reconnected;
        /// <summary>相手の通信が切れた(引数: 戻るのを待つ秒数。過ぎたら Claim できる)。</summary>
        public event Action<int> OpponentAway;
        /// <summary>通信が切れていた相手が戻った。</summary>
        public event Action OpponentBack;
        /// <summary>手番の残り時間(手番の席, 秒)。席が -1 なら時間の計測なし(終局後など)。</summary>
        public event Action<int, int> TurnTimer;
        /// <summary>両方の席の名前とレート(名前は無ければ null、レートはログインしていなければ -1)。対局の始まりに届く。</summary>
        public event Action<string[], int[]> PlayersUpdated;
        /// <summary>レートが動いた(新しいレート, 増減)。終局のあと、レートのある対局でだけ届く。</summary>
        public event Action<int, int> RatingChanged;

        // ---------- 多人数の部屋(ゴースト・トレンド) ----------
        /// <summary>始まる前の部屋の様子(いる人数, 最大人数, ホストの席)。人が出入りするたびに届く。</summary>
        public event Action<int, int, int> TableUpdated;
        /// <summary>席の通信が切れた(席, 戻るのを待つ秒数。過ぎたら Claim で CPU に代わってもらえる)。</summary>
        public event Action<int, int> SeatAway;
        /// <summary>その席を CPU が代わった(抜けた・戻らなかった・時間切れが続いた)。</summary>
        public event Action<int> SeatTakenOver;

        /// <summary>始まる前の部屋の人数(多人数の部屋。届くまでは 0)。</summary>
        public int TableCount { get; private set; }
        /// <summary>部屋の最大人数(多人数の部屋)。</summary>
        public int TableCapacity { get; private set; }
        /// <summary>ホストの席(多人数の部屋)。</summary>
        public int TableHost { get; private set; }
        /// <summary>自分がホスト(始まる前の部屋で「開始」を押せる人)か。</summary>
        public bool IsTableHost => TableCapacity > 0 && TableHost == LocalSeat;

        // 部品を省くと本物（WebSocket・ブラウザの保存場所・ブラウザのログイン）を使う
        public ServerConnection(string gameId, string url = DefaultUrl, ITextSocket socket = null, ISessionStore sessions = null,
            IIdTokenSource tokens = null)
        {
            if (!LobbyProtocol.IsGameId(gameId)) throw new ArgumentException("invalid game id", nameof(gameId));
            _gameId = gameId;
            _url = url;
            _sessionKey = "boardpia.session." + gameId;
            _socket = socket ?? new WebSocketConnection();
            _sessions = sessions ?? new BrowserSessionStore();
            _tokens = tokens ?? new BrowserIdTokenSource();
            _socket.Opened += OnOpened;
            _socket.MessageReceived += OnSocketMessage;
            _socket.Closed += OnClosed;
        }

        // 出来事の登録を外して、接続を捨てる
        public void Dispose()
        {
            _socket.Opened -= OnOpened;
            _socket.MessageReceived -= OnSocketMessage;
            _socket.Closed -= OnClosed;
            _socket.Dispose();
        }

        /// <summary>届いた出来事の処理、合図の送信、つなぎ直し。持ち主が毎フレーム呼ぶ(now は秒)。</summary>
        public void Update(double now)
        {
            _now = now;
            _socket.Update();
            // しばらく何も送っていなければ合図を送る
            if (_socket.State == SocketState.Open && _now >= _nextPingAt) SendRaw(LobbyProtocol.Ping());
            UpdateAuth();
            // 切れていて、次に試す時刻が来たら、つなぎ直す（期限を過ぎたらあきらめる）
            if (_reconnecting && _socket.State == SocketState.Closed && _now >= _reconnectAt)
            {
                if (_now >= _reconnectDeadline) GiveUpReconnecting();
                else _socket.Connect(_url);
            }
        }

        // ---------- 操作 ----------

        /// <summary>サーバーにつなぐ。このタブに対局の合言葉が残っていれば、その対局に戻ろうとする。</summary>
        public void Connect()
        {
            // もうつながっているなら、状態を戻すだけ
            if (_socket.State == SocketState.Open)
            {
                if (_lobbyPending) return; // ログインの確認が終わったらロビーに入る
                SetState(RoomCode != null || OpponentPresent ? ServerState.InRoom : ServerState.Lobby);
                return;
            }
            if (_socket.State == SocketState.Connecting || _reconnecting) return;
            // 合言葉が残っていれば、それを使って前の対局に戻ろうとする
            var saved = _sessions.Load(_sessionKey);
            _resumingSaved = State == ServerState.Offline && LobbyProtocol.IsToken(saved);
            if (_resumingSaved) _token = saved;
            SetState(ServerState.Connecting);
            _socket.Connect(_url);
        }

        // ランダムマッチを申し込む（つながっていなければ、つないでから）
        public void JoinRandom() => InLobby(() => SendLobby(LobbyProtocol.Quick(_gameId)));

        // ルームコードの部屋を作る
        public void CreateCodeRoom() => InLobby(() => SendLobby(LobbyProtocol.Create(_gameId)));

        // ルームコードの部屋に入る（数字 4 桁か先に確かめる）
        public void JoinCodeRoom(string code)
        {
            if (!LobbyProtocol.IsRoomCode(code))
            {
                Error?.Invoke("ルームコードは数字 4 桁です。");
                return;
            }
            InLobby(() => SendLobby(LobbyProtocol.Join(_gameId, code)));
        }

        // 部屋を出てロビーに戻る（合言葉も忘れる）
        public void LeaveRoom()
        {
            _afterConnect = null;
            _reconnecting = false;
            if (_socket.State == SocketState.Open && (State == ServerState.InRoom || State == ServerState.Matching))
                SendRaw(LobbyProtocol.Leave());
            ForgetSession();
            RoomCode = null;
            OpponentPresent = false;
            if (State == ServerState.InRoom || State == ServerState.Matching)
                SetState(_socket.State == SocketState.Open ? ServerState.Lobby : ServerState.Offline);
        }

        /// <summary>対局中のメッセージ(手・再戦)をサーバーへ送る。部屋にいないとき・つなぎ直している間は送らない。</summary>
        public void SendGameMessage(string message)
        {
            if (State == ServerState.InRoom) SendRaw(message);
        }

        /// <summary>
        /// 勝ちを申請する(相手が戻らない・相手の時間切れ)。サーバーが時刻を確かめ、認めれば Error で結果を知らせる。
        /// 多人数の部屋では「戻らない席を CPU に代わってもらう」「時間切れの人の手を進めてもらう」になる。
        /// </summary>
        public void Claim()
        {
            if (State == ServerState.InRoom) SendRaw(LobbyProtocol.Claim());
        }

        /// <summary>始まる前の部屋で、ホストが対局を始める(多人数の部屋)。</summary>
        public void StartTable()
        {
            if (State == ServerState.InRoom) SendRaw(LobbyProtocol.Start());
        }

        // ---------- サーバーから ----------

        void OnOpened()
        {
            // つながったら合図の時計を始め、ログインを確かめ直す
            _nextPingAt = _now + PingInterval;
            // 接続のたびにログインを確かめ直す(つなぎ直すと接続が新しくなり、サーバーは前の接続のログインを知らない)
            StartAuth();
            // つなぎ直し・再読み込みのあとなら、合言葉で同じ席に戻る
            if (_reconnecting || _resumingSaved)
            {
                SendRaw(LobbyProtocol.Resume(_token)); // 席のユーザーは部屋に入ったときに決まっているので、戻るのは待たない
                return;
            }
            EnterLobbyWhenReady();
        }

        // ---------- ログイン ----------

        // ログインの確認を始める（まず ID トークンをブラウザに頼む）
        void StartAuth()
        {
            SignedIn = false;
            DisplayName = null;
            _tokens.Request();
            _authStep = AuthStep.WaitingToken;
            _authDeadline = _now + AuthTimeout;
        }

        // ログインの確認を進める（毎フレーム）
        void UpdateAuth()
        {
            if (_authStep == AuthStep.WaitingToken)
            {
                if (_tokens.TryTake(out var idToken))
                {
                    if (LobbyProtocol.IsIdToken(idToken) && _socket.State == SocketState.Open)
                    {
                        SendRaw(LobbyProtocol.Auth(idToken));
                        _authStep = AuthStep.WaitingReply;
                        _authDeadline = _now + AuthTimeout;
                    }
                    else FinishAuth(); // ログインしていない
                }
                else if (_now >= _authDeadline) FinishAuth();
            }
            else if (_authStep == AuthStep.WaitingReply && _now >= _authDeadline)
            {
                FinishAuth(); // 返事がない: ログインしていない扱いで進む
            }
        }

        // 確認を終えて、ロビーに入れるなら入る
        void FinishAuth()
        {
            _authStep = AuthStep.Idle;
            TryEnterLobby();
        }

        /// <summary>ログインの確認が終わったら(終わっていればすぐ)ロビーに入り、押されていた操作を続ける。</summary>
        void EnterLobbyWhenReady()
        {
            _lobbyPending = true;
            TryEnterLobby();
        }

        // 待っていて、確認も終わっていればロビーに入り、押されていた操作を続ける
        void TryEnterLobby()
        {
            if (!_lobbyPending || _authStep != AuthStep.Idle) return;
            _lobbyPending = false;
            SetState(ServerState.Lobby);
            RunAfterConnect();
        }

        void OnSocketMessage(string message)
        {
            // 「@」で始まらないものは対局のメッセージなので、そのまま画面へ渡す
            if (!LobbyProtocol.IsLobbyMessage(message))
            {
                GameMessage?.Invoke(message);
                return;
            }
            if (!LobbyProtocol.TryParse(message, out var lobby)) return; // 知らない種類は読み飛ばす
            switch (lobby.Kind)
            {
                // 部屋に入った（席とルームコードが決まる）
                case LobbyMessageKind.Joined:
                    LocalSeat = lobby.Seat;
                    RoomCode = lobby.Code;
                    OpponentPresent = lobby.OpponentPresent;
                    SetState(ServerState.InRoom);
                    JoinedRoom?.Invoke();
                    break;
                // 合言葉が届いたので、タブの中にも覚える
                case LobbyMessageKind.Token:
                    _token = lobby.Token;
                    _sessions.Save(_sessionKey, lobby.Token);
                    break;
                case LobbyMessageKind.Resumed:
                    OnResumed(lobby);
                    break;
                // 相手が来た
                case LobbyMessageKind.OpponentJoined:
                    OpponentPresent = true;
                    OpponentJoined?.Invoke();
                    break;
                // 相手が出ていった
                case LobbyMessageKind.OpponentLeft:
                    ForgetSession();
                    OpponentPresent = false;
                    RoomCode = null;
                    SetState(ServerState.Lobby);
                    OpponentLeft?.Invoke();
                    break;
                // だれかの通信が切れた（多人数の部屋は席の番号つき）
                case LobbyMessageKind.OpponentAway:
                    if (lobby.Seat >= 0) SeatAway?.Invoke(lobby.Seat, lobby.Seconds);
                    else OpponentAway?.Invoke(lobby.Seconds);
                    break;
                // 始まる前の部屋の人数が変わった
                case LobbyMessageKind.Table:
                    TableCount = lobby.Count;
                    TableCapacity = lobby.Capacity;
                    TableHost = lobby.Host;
                    OpponentPresent = lobby.Count > 1;
                    TableUpdated?.Invoke(lobby.Count, lobby.Capacity, lobby.Host);
                    break;
                // 席を CPU が代わった
                case LobbyMessageKind.CpuSeat:
                    SeatTakenOver?.Invoke(lobby.Seat);
                    break;
                case LobbyMessageKind.OpponentBack:
                    OpponentBack?.Invoke();
                    break;
                // 手番の残り時間
                case LobbyMessageKind.Turn:
                    TurnTimer?.Invoke(lobby.Seat, lobby.Seconds);
                    break;
                // 勝ち・負けが決まった（相手が戻らない・時間切れ）
                case LobbyMessageKind.Won:
                case LobbyMessageKind.Lost:
                    EndMatch(EndText(lobby.Kind == LobbyMessageKind.Won, lobby.Reason));
                    break;
                // ログインが受け付けられた
                case LobbyMessageKind.Authed:
                    SignedIn = true;
                    DisplayName = lobby.Name;
                    if (_authStep == AuthStep.WaitingReply) FinishAuth();
                    break;
                // 両者の名前とレート
                case LobbyMessageKind.Players:
                    PlayersUpdated?.Invoke(lobby.Names, lobby.Ratings);
                    break;
                // レートが動いた
                case LobbyMessageKind.Rated:
                    RatingChanged?.Invoke(lobby.Rating, lobby.Delta);
                    break;
                case LobbyMessageKind.Error:
                    OnServerError(lobby.ErrorCode);
                    break;
            }
        }

        // 合言葉で同じ席に戻れた
        void OnResumed(LobbyMessage lobby)
        {
            LocalSeat = lobby.Seat;
            RoomCode = lobby.Code;
            OpponentPresent = lobby.OpponentPresent;
            // 通信が切れてつなぎ直した場合
            if (_reconnecting)
            {
                _reconnecting = false;
                _reconnectTries = 0;
                Reconnected?.Invoke();
                return;
            }
            // ページを再読み込みしたあと: 画面には「部屋に入った」として知らせ、画面は対局に戻る
            _resumingSaved = false;
            IsResuming = true;
            SetState(ServerState.InRoom);
            JoinedRoom?.Invoke();
            IsResuming = false;
        }

        // サーバーからのエラーを、種類ごとに扱う
        void OnServerError(string code)
        {
            if (code == LobbyErrors.TooEarly) return; // まだ申請できない: 画面の残り時間のとおりに待つ
            if (code == LobbyErrors.AuthFailed)
            {
                // ログインを確かめられなかった(期限切れなど): 何も言わずにログインしていない扱いで進む
                if (_authStep == AuthStep.WaitingReply) FinishAuth();
                return;
            }
            // 対局がもう残っていなかった
            if (code == LobbyErrors.SessionExpired)
            {
                ForgetSession();
                if (_resumingSaved)
                {
                    // 再読み込み前の対局はもう終わっていた: 何も言わずにロビーへ(押していた操作があれば続ける)
                    _resumingSaved = false;
                    EnterLobbyWhenReady();
                    return;
                }
                if (_reconnecting)
                {
                    _reconnecting = false;
                    EndMatch("対局は終了しました。（通信が切れている間に、相手が勝ちを申請したか退出しました）");
                    return;
                }
            }
            // ほかのエラーは日本語にして画面に知らせる
            if (State == ServerState.Matching) SetState(ServerState.Lobby);
            Error?.Invoke(ErrorText(code));
        }

        void OnClosed(string reason)
        {
            // 対局中に切れた: 部屋はサーバーに残っているので、つなぎ直して同じ席に戻る
            if ((State == ServerState.InRoom || _reconnecting) && _token != null)
            {
                if (!_reconnecting)
                {
                    _reconnecting = true;
                    _reconnectTries = 0;
                    _reconnectDeadline = _now + ReconnectGiveUp;
                    ConnectionLost?.Invoke();
                }
                _reconnectAt = _now + Math.Min(MaxReconnectDelay, Math.Pow(2, _reconnectTries++));
                return;
            }

            // それ以外で切れた: 状態を全部戻して、オフラインにする
            bool wasInRoom = State == ServerState.InRoom;
            bool wasConnecting = State == ServerState.Connecting;
            _authStep = AuthStep.Idle;
            _lobbyPending = false;
            _afterConnect = null;
            _resumingSaved = false;
            RoomCode = null;
            OpponentPresent = false;
            SetState(ServerState.Offline);
            if (wasInRoom) Error?.Invoke("通信が切断されました。");
            else if (wasConnecting) Error?.Invoke("サーバーに接続できませんでした。");
        }

        // つなぎ直しをあきらめた
        void GiveUpReconnecting()
        {
            _reconnecting = false;
            ForgetSession();
            RoomCode = null;
            OpponentPresent = false;
            SetState(ServerState.Offline);
            Error?.Invoke("通信が切断されました。");
        }

        // ---------- 内部 ----------

        /// <summary>サーバーにつながっていなければつなぎ、つながってから action を実行する。</summary>
        void InLobby(Action action)
        {
            if (_socket.State == SocketState.Open && !_resumingSaved && !_lobbyPending)
            {
                action();
                return;
            }
            _afterConnect = action;
            Connect();
        }

        // 待たせていた操作があれば実行する
        void RunAfterConnect()
        {
            var next = _afterConnect;
            _afterConnect = null;
            next?.Invoke();
        }

        // ロビーの申し込みを送り、相手を待つ状態にする
        void SendLobby(string message)
        {
            SetState(ServerState.Matching);
            if (!SendRaw(message))
            {
                SetState(ServerState.Offline);
                Error?.Invoke("サーバーに接続できませんでした。");
            }
        }

        /// <summary>対局が決着した(勝ち・負け)。部屋を出てロビーへ戻り、画面には理由を知らせる。</summary>
        void EndMatch(string text)
        {
            ForgetSession();
            RoomCode = null;
            OpponentPresent = false;
            SetState(_socket.State == SocketState.Open ? ServerState.Lobby : ServerState.Offline);
            Error?.Invoke(text);
        }

        // 合言葉を忘れる（メモリからもタブの中からも）
        void ForgetSession()
        {
            _token = null;
            _sessions.Delete(_sessionKey);
        }

        // サーバーに送る（送るたびに次の合図を先に延ばす）
        bool SendRaw(string message)
        {
            _nextPingAt = _now + PingInterval;
            return _socket.Send(message);
        }

        // 状態を変えて画面に知らせる
        void SetState(ServerState s)
        {
            State = s;
            StateChanged?.Invoke();
        }

        // 勝ち負けの理由を文にする
        static string EndText(bool won, string reason)
        {
            if (reason == LobbyEndReasons.Timeout)
                return won ? "相手が時間切れになったため、あなたの勝ちです。" : "時間切れのため、あなたの負けです。";
            return won ? "相手が戻らなかったため、あなたの勝ちです。" : "通信が切れたまま戻れなかったため、あなたの負けです。";
        }

        // サーバーのエラーの種類を、利用者に見せる文にする
        static string ErrorText(string code)
        {
            switch (code)
            {
                case LobbyErrors.RoomNotFound: return "ルームが見つかりません。コードを確かめてください。";
                case LobbyErrors.RoomFull: return "そのルームは満員です。";
                case LobbyErrors.ServerBusy: return "サーバーが混み合っています。少し待ってからもう一度お試しください。";
                case LobbyErrors.SessionExpired: return "対局は終了しました。";
                case LobbyErrors.NotHost: return "対局を始められるのは、ルームを作った人だけです。";
                case LobbyErrors.NotEnoughPlayers: return "まだ人数が足りません。";
                default: return "サーバーとの通信でエラーが起きました。";
            }
        }
    }
}
