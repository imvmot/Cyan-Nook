# 外部アクションフィード用 受け渡しサーバー (nginx)

Cyan-Nook の外部アクションフィード機能で使う、**JSON 2つと画像 1枚を受け渡すだけの小さなサーバー**です。
nginx の標準機能 (`dav_methods PUT`) だけで動くため、カスタムコードはありません。

```
外部エージェント (Hermes 等) ── PUT action.json ──▶ ┌─────────────┐
外部エージェント ◀── GET context.json / camera.jpg ── │ nginx (このサーバー) │
Cyan-Nook ◀──────── GET action.json ─────────────── │  /feed-data/ に保存  │
Cyan-Nook ── PUT context.json / camera.jpg ────────▶ └─────────────┘
```

| ファイル | 書き手 | 読み手 | 内容 |
|---|---|---|---|
| `action.json` | 外部エージェント | Cyan-Nook | キャラクターへの行動指示 (LLM レスポンスと同一スキーマ) |
| `context.json` | Cyan-Nook | 外部エージェント | キャラの状態・位置・視界情報 |
| `camera.jpg` | Cyan-Nook | 外部エージェント | キャラクター視点の画像 |

## 前提

- Docker + Docker Compose が動く常時稼働マシン (外部エージェントと同居させると管理が楽)
- **閉じたネットワーク (LAN / Tailscale) 内での利用限定**。認証が無いため、インターネットに公開しないでください

## セットアップ

```bash
mkdir cyan-feed && cd cyan-feed
# このフォルダの nginx-feed.conf と docker-compose.yml を置く

mkdir feed-data
# nginx コンテナ (worker は uid 101) が書き込めるようにする
sudo chown 101:101 feed-data

docker compose up -d
```

## 動作確認

```bash
# PUT (201 Created / 204 No Content が返れば成功)
echo '{"test": 1}' > /tmp/t.json
curl -si -X PUT -H "Content-Type: application/json" \
  --data-binary @/tmp/t.json http://localhost:8093/feed/action.json | head -1

# GET (今書いた内容が返る)
curl -s http://localhost:8093/feed/action.json

# ファイルとしても確認できる (デバッグはこれが一番早い)
cat feed-data/action.json
```

別マシンからは `localhost` をサーバーの LAN / Tailscale アドレスに読み替えてください。

## Cyan-Nook 側の設定

LLM 設定パネルの「外部アクションフィード」セクションに以下を入力 (`<feed-host>` はサーバーのアドレス):

| 設定欄 | 値 |
|---|---|
| action subscribe URL | `http://<feed-host>:8093/feed/action.json` |
| context publish URL | `http://<feed-host>:8093/feed/context.json` |
| camera publish URL | `http://<feed-host>:8093/feed/camera.jpg` |

## トラブルシューティング

| 症状 | 原因と対処 |
|---|---|
| PUT が 403 / 500 | `feed-data` の書き込み権限。`sudo chown 101:101 feed-data` を再確認 |
| PUT が 404 | 許可したファイル以外のパス (ファイル名の綴り・拡張子を確認)。許可リスト方式のため未知の名前は拒否される |
| 書いたのに反映されない | `cat feed-data/action.json` で実物を確認。中身が変わっていれば受け渡しは成功しており、問題は書き手側の JSON 内容か読み手側の設定 |
| WebGL 版で PUT だけ失敗 | CORS プリフライト。`nginx-feed.conf` の `Access-Control-Allow-*` ヘッダを削っていないか確認 |

## カメラ中継 (任意機能)

Cyan-Nook のディスプレイ1 / 2 には、Webカメラや画面共有の代わりに **URL の映像** (静止画の定期取得 / MJPEG) を映せます。
ブラウザ (WebGL 版) は別サイトの画像を CORS の許可が無いと読めず、カメラや監視ソフトには認証も必要なため、
このサーバーで中継して CORS ヘッダと認証を付けます。**認証情報はサーバー側の `.env` / `go2rtc.yaml` にだけ置き、Cyan-Nook には中継の URL だけを入れます。**

### 中継の仕組み (スロット式)

`.env` の `CAMn_URL` (中継先) と `CAMn_AUTH` (Authorization ヘッダの値) を 4 つまで設定でき、
Cyan-Nook には `http://<feed-host>:8094/cam/1` 〜 `/cam/4` を入れます。

| 中継先 | `CAMn_URL` の例 | `CAMn_AUTH` |
|---|---|---|
| Home Assistant (静止画) | `http://192.168.x.x:8123/api/camera_proxy/camera.xxx?width=640` | `Bearer <長期アクセストークン>` |
| Home Assistant (MJPEG) | `http://192.168.x.x:8123/api/camera_proxy_stream/camera.xxx` | `Bearer <長期アクセストークン>` |
| 静止画 URL を持つカメラ (Basic 認証) | `http://192.168.x.x/snapshot.jpg` (URL はカメラの説明書を参照) | `Basic <ID:パスワードを base64>` |
| go2rtc で変換したカメラ (静止画) | `http://go2rtc:1984/api/frame.jpeg?src=<ストリーム名>` | 空 |
| go2rtc で変換したカメラ (MJPEG) | `http://go2rtc:1984/api/stream.mjpeg?src=<ストリーム名>` | 空 |
| 公開カメラの静止画 | `https://example.com/live/camera.jpg` | 空 |

- `CAMn_URL` はパスまで書き、クエリ (`?width=640` 等) もここに書きます (Cyan-Nook 側の URL に付けたクエリは中継先に渡りません)
- **使わないスロットも、`.env.example` にある 12 個の変数は空で残してください** (変数が無いと nginx が起動できません)
- Basic 認証の値は `echo -n 'ID:パスワード' | base64` で作れます
- ホスト名は IP アドレスが確実です (`xxx.local` のような mDNS 名はコンテナ内から引けないことが多い)。
  中継先は使う時に名前解決するので、中継先が落ちていてもフィードの受け渡しは止まりません

### 画像を読めるページ (許可オリジン)

中継の画像は、**Cyan-Nook を開いているページからだけ読める**ようにしています。
許可が「全てのサイト」だと、LAN / Tailscale につながったパソコンで悪意のあるサイトを開いた時に、
そのサイトがブラウザ経由で中継の画像を読み取り、外へ送れてしまうためです。

- `http://localhost` / `http://127.0.0.1` で Cyan-Nook を開く場合は、設定不要です (ポート番号は問いません)
- それ以外の URL (ローカル IP、Tailscale のホスト名など) で開く場合は、`.env` の `CAM_ALLOWED_ORIGIN1`〜`4` にその URL を書きます
  - 書くのは「スキーム://ホスト:ポート」だけです (例: `http://192.168.0.10:8080`)。`/` 以降と末尾の `/` は付けません
  - 確実なのは、Cyan-Nook を開いたタブで開発者ツールのコンソールに `location.origin` と打って出た値をそのまま書く方法です
  - `.env` を書き換えたら `docker compose ... up -d` で作り直します (`restart` では `.env` が読み直されません)
- 許可していないページからの要求には 403 を返します。curl や Unity エディタはページを持たない (Origin ヘッダを送らない) ので制限されません
- これはブラウザ経由の読み取りを防ぐものです。LAN の他の機器から直接アクセスされるのは防げないので、下の「セキュリティ上の注意」も参照してください
- Cyan-Nook を https で開いている場合、ブラウザは http の中継を読み込みません (混在コンテンツ)。localhost で開くか、中継も https にしてください

### RTSP のカメラ・Digest 認証のカメラ (go2rtc)

多くの防犯カメラは RTSP (動画配信) しか出さず、ブラウザでは扱えません。Digest 認証も nginx では付けられません。
これらは [go2rtc](https://github.com/AlexxIT/go2rtc) で静止画 / MJPEG に変換し、そのURLをスロットに入れます。
go2rtc は RTSP・ONVIF・各社独自の方式など多くのカメラに対応した変換ソフトで、Home Assistant や Frigate も内部で使っています。

- `go2rtc.yaml.example` を `go2rtc.yaml` にコピーし、カメラの URL (ID/パスワード込み) を書きます
- go2rtc のポートは外に公開しません (API でストリームの追加等もできるため)。nginx からサービス名 `go2rtc` で使います
- H.264 / H.265 の映像を静止画・MJPEG にする時は go2rtc が ffmpeg で解読するため、動いているマシンの CPU を使います

### 起動と確認

```bash
cp .env.example .env      # CAMn_URL / CAMn_AUTH を書き換える
chmod 600 .env

# 中継だけ使う場合
docker compose -f docker-compose.yml -f docker-compose.cam.yml up -d
# go2rtc も使う場合
cp go2rtc.yaml.example go2rtc.yaml && chmod 600 go2rtc.yaml
docker compose -f docker-compose.yml -f docker-compose.cam.yml -f docker-compose.go2rtc.yml up -d

# 確認 (静止画: 200 image/jpeg で数十KB以上 / MJPEG: 200 multipart/x-mixed-replace)
curl -s -o /tmp/cam.jpg -w "%{http_code} %{content_type} %{size_download}\n" http://localhost:8094/cam/1
curl -s -m 3 -o /dev/null -w "%{http_code} %{content_type}\n" http://localhost:8094/cam/2
```

| 結果 | 原因 |
|---|---|
| 404 | そのスロットの `CAMn_URL` が空 |
| 401 / 403 (curl で確認した時) | `CAMn_AUTH` が違う (トークン・ID/パスワード) |
| curl では映るのに Cyan-Nook だけ映らない | 開いている URL が許可オリジンに入っていない (ブラウザの開発者ツールの Network で `/cam/n` が 403)。`CAM_ALLOWED_ORIGINn` を見直す |
| 502 / 504 | 中継先に届かない (`CAMn_URL` のホスト・ポートの間違い、ホスト名が引けない) |
| nginx が起動しない | `docker logs cyan-feed` を確認。`.env` に 12 個の変数が揃っているか、`nginx-cam.conf.template` が**ファイルとして**置かれているか (先に同名のフォルダを作ると、その中にコピーされて読み込まれない。Docker もファイルが無いまま起動すると同名の空フォルダを作る) |

### Cyan-Nook 側

- LLM 設定パネルの「ディスプレイ1 / ディスプレイ2」で、映すものに URL (Snapshot) か URL (MJPEG) を選び、中継の URL と更新間隔 (静止画の取り直し秒数) を入れます
- URL の映像は LLM へ別送りしません。部屋の中でキャラクターの視界に入った時だけ、キャラクター視点の画像 (camera.jpg 含む) に写ります
- YouTube 等の動画ページは映せません (ブラウザの仕組み上、ページや埋め込み動画の中身は読めないため)
- Cyan-Nook に入れた URL は設定のエクスポートにそのまま書き出されます。URL にトークン等を直接書かず、認証は中継側で付けてください
- MJPEG がエラーにならずに止まった (最後の画面のまま固まった) 場合は、映すものを一度 OFF にしてから選び直すと繋ぎ直します
- 負荷の目安: 静止画は取り直しの瞬間だけ、MJPEG は見ている間ずっと中継先 (Home Assistant / go2rtc) の CPU を使います。迷ったら静止画 + 間隔 2〜5 秒

## セキュリティ上の注意

- このサーバーに書き込める人は誰でもキャラクターを操作でき、カメラ画像 (キャラ視点の 3D 画面) を閲覧できます
- 許可リスト方式 (決まったファイル名のみ) のため任意ファイルの設置はできませんが、認証はありません。**必ず閉域ネットワーク内で運用してください**
- カメラ中継を有効にすると、同じネットワークの機器から中継 URL に直接アクセスすればカメラ画像を見られます (ブラウザで開いた別のサイトからの読み取りは許可オリジンで防いでいます)。閉域ネットワーク内でのみ使ってください
- カメラ中継のポート (`docker-compose.cam.yml` の `"8094:81"`) も、Cyan-Nook を開くパソコンが Tailscale 経由なら `"100.x.x.x:8094:81"`、同じパソコンなら `"127.0.0.1:8094:81"` にすると、LAN の他の機器から見えなくなります
- 露出を最小にしたい場合は、`docker-compose.yml` の ports を `"100.x.x.x:8093:80"` のように Tailscale アドレスへのバインドに変更すると、LAN 側からは見えなくなります
