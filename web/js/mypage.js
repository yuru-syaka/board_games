/* マイページ（/mypage/）。名前を決める・変える、自分の成績、ログアウト、アカウントの削除（ステップ 5-4）。
   API はログインのトークン付きで呼ぶ（BoardPiaAuth.fetchApi）。名前は文字として入れる（textContent / value）。 */
(function () {
  'use strict';
  const EN = (document.documentElement.lang || '').startsWith('en'); // 英語のページ（/en/）か
  const auth = window.BoardPiaAuth;
  const $ = function (id) { return document.getElementById(id); };
  const params = new URLSearchParams(location.search);

  /** 戻り先は、このサイトの中のパスだけ（よそのサイトに飛ばされないように）。 */
  function safePath(p) {
    return typeof p === 'string' && p.charAt(0) === '/' && p.charAt(1) !== '/' && p.charAt(1) !== '\\' ? p : null;
  }

  function showSignedOut() {
    $('mypage-status').hidden = true;
    $('signed-out').hidden = false;
    $('login-button').addEventListener('click', function () { auth.signIn('/mypage/'); });
  }

  function setMessage(el, text, kind) {
    el.textContent = text;
    el.className = 'form-message' + (kind ? ' ' + kind : '');
  }

  async function load() {
    if (!auth || !auth.isConfigured() || !auth.isSignedIn()) return showSignedOut();
    const res = await auth.fetchApi('/api/me');
    if (res.status === 401) {
      auth.forget(); // ログインの期限が切れていた
      return showSignedOut();
    }
    if (res.status !== 200 || !res.data || !res.data.player) {
      $('mypage-status').textContent = EN ? 'Could not load. Please wait a moment and reload the page.' : '読み込めませんでした。時間をおいて、ページを読み込み直してください。';
      $('mypage-status').classList.add('error');
      return;
    }
    const player = res.data.player;
    $('mypage-status').hidden = true;
    $('signed-in').hidden = false;

    // 名前
    const input = $('name-input');
    input.value = player.name || '';
    const next = safePath(params.get('next'));
    $('welcome').hidden = !!player.name; // 名前がまだなら、まず決めてもらう

    // 成績
    const count = window.boardpiaStatsRows($('stats-body'), player.games);
    $('stats-table').hidden = count === 0;
    $('stats-empty').hidden = count > 0;
    $('profile-link').href = (EN ? '/en/player/?id=' : '/player/?id=') + encodeURIComponent(player.id);

    // ログアウト
    const claims = auth.getClaims();
    $('signed-in-as').textContent = claims && claims.email ? (EN ? 'Signed in as ' + claims.email + '.' : claims.email + ' でログインしています。') : '';
    $('logout-button').addEventListener('click', function () { auth.signOut(); });

    // 名前の保存
    $('name-form').addEventListener('submit', async function (e) {
      e.preventDefault();
      const save = $('name-save');
      save.disabled = true;
      setMessage($('name-message'), EN ? 'Saving…' : '保存しています…');
      const r = await auth.fetchApi('/api/me/name', { method: 'PUT', body: { name: input.value } });
      save.disabled = false;
      if (r.status === 200 && r.data) {
        input.value = r.data.name;
        setMessage($('name-message'), EN ? 'Saved. It can take about a minute to show up in the rankings.' : '保存しました。ランキングへの反映には 1 分ほどかかることがあります。', 'ok');
        $('welcome').hidden = true;
        if (next) {
          $('next-anchor').href = next;
          $('next-link').hidden = false;
        }
      } else if (r.status === 401) {
        setMessage($('name-message'), EN ? 'Your sign-in has expired. Please log in again.' : 'ログインの期限が切れました。もう一度ログインしてください。', 'error');
      } else {
        setMessage($('name-message'), (!EN && r.data && r.data.message) || (EN ? 'Could not save. Please try again later.' : '保存できませんでした。時間をおいてお試しください。'), 'error');
      }
    });

    // アカウントの削除
    const confirmBox = $('delete-confirm');
    const del = $('delete-button');
    confirmBox.addEventListener('change', function () { del.disabled = !confirmBox.checked; });
    del.addEventListener('click', async function () {
      if (!confirmBox.checked) return;
      if (!window.confirm(EN ? 'Delete your account? This cannot be undone.' : 'アカウントを削除します。元に戻せません。よろしいですか？')) return;
      del.disabled = true;
      setMessage($('delete-message'), EN ? 'Deleting…' : '削除しています…');
      const r = await auth.fetchApi('/api/me', { method: 'DELETE' });
      if (r.status === 200) {
        setMessage($('delete-message'), EN ? 'Your account was deleted. Returning to the home page.' : 'アカウントを削除しました。トップページに戻ります。', 'ok');
        setTimeout(function () { auth.signOut(); }, 1500); // ログイン画面側の記憶も消してトップへ
      } else {
        del.disabled = false;
        setMessage($('delete-message'), (!EN && r.data && r.data.message) || (EN ? 'Could not delete. Please try again later.' : '削除できませんでした。時間をおいてお試しください。'), 'error');
      }
    });
  }

  load();
})();
