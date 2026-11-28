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

Cyan-Nook の WebCam / 画面共有の表示面には、Webカメラや画面共有の代わりに **URL の映像** (静止画の定期取得 / MJPEG) を映せます。
ブラウザ (WebGL 版) は別サイトの画像を CORS の許可が無いと読めず、Home Assistant のカメラはトークンも必要なため、
このサーバーで中継して CORS ヘッダとトークンを付けます。**トークンはサーバー側の `.env` にだけ置き、Cyan-Nook には中継の URL だけを入れます。**

```bash
cp .env.example .env      # HA_URL / HA_TOKEN / HA_CAMERA_ENTITY を書き換える
chmod 600 .env
docker compose -f docker-compose.yml -f docker-compose.cam.yml up -d

# 確認 (JPEG が返れば成功。サイズが数十KB以上あるはず)
curl -s -o /tmp/cam.jpg -w "%{http_code} %{content_type} %{size_download}
" http://localhost:8094/cam/ha-snapshot
```

起動しない・フィードまで止まった場合は `docker logs cyan-feed` を確認してください。カメラ中継の設定ミス
(`.env` の値の不足、`HA_URL` のホスト名が解決できない等) があると nginx 全体が起動できません。
`docker compose up -d` (カメラ中継の重ね合わせ無し) で起動し直せば、フィードだけは動きます。

| 中継 URL | Cyan-Nook の取得元 | 内容 |
|---|---|---|
| `http://<feed-host>:8094/cam/ha-snapshot` | URL (Snapshot) | Home Assistant のカメラの静止画。`?width=640` を付けると縮小して返る |
| `http://<feed-host>:8094/cam/ha-mjpeg` | URL (MJPEG) | Home Assistant のカメラの MJPEG ストリーム |

- Cyan-Nook 側は LLM 設定パネルの「WebCam表示 / 画面共有表示」で取得元を選び、URL と更新間隔 (静止画の取り直し秒数) を入れて、WebCam / 画面共有のトグルを ON にします
- カメラを増やす場合や公開カメラを中継する場合は `nginx-cam.conf.template` の location を複製してください (例をコメントで記載)
- URL の映像は LLM へ別送りしません。部屋の中でキャラクターの視界に入った時だけ、キャラクター視点の画像 (camera.jpg 含む) に写ります
- YouTube 等の動画ページは映せません (ブラウザの仕組み上、ページや埋め込み動画の中身は読めないため)
- Cyan-Nook に入れた URL は設定のエクスポートにそのまま書き出されます。URL にトークン等を直接書かず、認証は中継側で付けてください
- MJPEG がエラーにならずに止まった (最後の画面のまま固まった) 場合は、WebCam / 画面共有のトグルを OFF→ON すると繋ぎ直します

## セキュリティ上の注意

- このサーバーに書き込める人は誰でもキャラクターを操作でき、カメラ画像 (キャラ視点の 3D 画面) を閲覧できます
- 許可リスト方式 (決まったファイル名のみ) のため任意ファイルの設置はできませんが、認証はありません。**必ず閉域ネットワーク内で運用してください**
- カメラ中継を有効にすると、中継 URL を知っている人は誰でもカメラ画像を見られます。閉域ネットワーク内でのみ使ってください
- 露出を最小にしたい場合は、`docker-compose.yml` の ports を `"100.x.x.x:8093:80"` のように Tailscale アドレスへのバインドに変更すると、LAN 側からは見えなくなります
