#!/usr/bin/env bash
# ミラー結合試験: 元(O)＋ミラー(M)＋MP3の送信を起動し、Chromiumでミラー経由の再生などを確認する。
# 使い方: mirror.sh <listed|any>   環境変数: APP(ビルド先) WORK SRC_PASS VIEW_PASS（browser-mirror.mjsはカレントにある前提）
set -uo pipefail
phase="$1"
# 直前のフェーズのアプリが終了しきる前でも干渉しないよう、フェーズごとにポートを分ける
off=0; [ "$phase" = any ] && off=300
O_VIEW=$((18180+off)); O_SRC=$((18100+off)); M_VIEW=$((18181+off)); M_SRC=$((18101+off)); DEAD=18199
M_URL="http://127.0.0.1:$M_VIEW/live-abc_mirror-1"
pids=()
cleanup() { for p in "${pids[@]}"; do kill "$p" 2>/dev/null || true; done; }
trap cleanup EXIT

if [ "$phase" = listed ]; then
  # 登録ミラー = 不通(DEAD) → 実在(M)。順番はミラーが先。登録外は使わない。
  allowed="http://127.0.0.1:$DEAD/live-abc_mirror-1;$M_URL"; extra="--mirror-first --mirror-policy listed"
else
  # 登録は不通のみ。Mは登録外で、「誰でも」モードのため確認ダイアログが出る。
  allowed="http://127.0.0.1:$DEAD/live-abc_mirror-1"; extra="--mirror-policy any"
fi

dotnet "$APP/BatonE2E.Console.dll" --source-port $O_SRC --view-port $O_VIEW --source-password "$SRC_PASS" --password "$VIEW_PASS" \
  --title "テスト配信" --view-path /live-abc --rate-max 0 --max-conn-per-client 20 --cert-dir "$WORK/cert-o-$phase" \
  --allowed-mirrors "$allowed" $extra > "$WORK/mirror-origin-$phase.log" 2>&1 &
pids+=($!)
for _ in $(seq 1 60); do curl -fs "http://127.0.0.1:$O_VIEW/live-abc" >/dev/null && break; sleep 0.5; done

ffmpeg -loglevel error -re -stream_loop -1 -f lavfi -i "sine=frequency=440" -t 150 -ar 44100 -ac 2 -b:a 96k \
  -f mp3 -content_type audio/mpeg "icecast://source:$SRC_PASS@127.0.0.1:$O_SRC/stream" &
pids+=($!)
sleep 2

dotnet "$APP/BatonE2E.Console.dll" --source-port $M_SRC --view-port $M_VIEW --password "$VIEW_PASS" --max-conn-per-client 20 --rate-max 0 \
  --cert-dir "$WORK/cert-m-$phase" --upstream "http://127.0.0.1:$O_VIEW/live-abc" --mirror-number 1 > "$WORK/mirror-m-$phase.log" 2>&1 &
pids+=($!)

# ミラーが元へ接続して視聴者を受けられるまで待つ（503の間はnode側で READY にならない）
here="$(cd "$(dirname "$0")" && pwd)"
ready=0
for _ in $(seq 1 30); do
  if timeout 8 node "$here/receive.mjs" "ws://127.0.0.1:$M_VIEW/live-abc_mirror-1/ws" "$VIEW_PASS" /dev/null 300 6000 2>&1 | grep -q READY; then ready=1; break; fi
  sleep 1
done
if [ $ready -ne 1 ]; then echo "::error::ミラーが準備できない"; cat "$WORK/mirror-m-$phase.log"; exit 1
fi
echo "ミラー準備OK"

node browser-mirror.mjs "http://127.0.0.1:$O_VIEW/live-abc" "$VIEW_PASS" "$phase" "127.0.0.1:$M_VIEW" "$M_URL"
rc=$?
if [ $rc -ne 0 ]; then echo "--- 元のログ"; tail -n 40 "$WORK/mirror-origin-$phase.log"; echo "--- ミラーのログ"; tail -n 40 "$WORK/mirror-m-$phase.log"; fi
exit $rc
