@echo off
chcp 932 >nul
setlocal
title Tailscale Funnel 10000 TLSあり・未対応（窓を閉じると停止）

rem ============================================================
rem  Tailscale Funnel 公開用バッチ  外向き10000番ポート
rem
rem  【現在のBatonE2Eでは使えません】視聴ポートがTLS（https）に未対応のため、接続できません。
rem  将来、視聴ポートにTLSを足したとき用です。通常は funnel_10000_start.bat を使ってください。
rem  BatonE2Eの「視聴ポート」（既定8080）をインターネットへ公開します。
rem  この窓を開いている間だけ公開されます。窓を閉じると停止します。
rem
rem  注意: 公開するのは視聴ポートだけです。配信ソフトが接続する
rem        source用のポート（既定8000）は公開しないでください。
rem  転送先がhttps（自己署名証明書でも可）の場合用です。
rem
rem  Funnelで使える外向きポートは 443 と 8443 と 10000 だけです。
rem  同じ外向きポートを複数の窓で同時には使えません。
rem  このファイルはShift-JIS形式です。メモ帳で編集するときは文字コードを変えずに保存してください。
rem ============================================================

rem ===== 設定 =====
rem VIEW_PORT はBatonE2Eの「視聴ポート」に合わせてください。
set "VIEW_PORT=8080"
set "FUNNEL_PORT=10000"
rem ================

set "TS=tailscale"
where tailscale >nul 2>&1
if errorlevel 1 (
  if exist "%ProgramFiles%\Tailscale\tailscale.exe" (
    set "TS=%ProgramFiles%\Tailscale\tailscale.exe"
  ) else (
    echo [エラー] Tailscaleが見つかりません。インストールされているか確認してください。
    pause
    exit /b 1
  )
)

echo [注意] 現在のBatonE2Eの視聴ポートはTLS未対応のため、このバッチでは接続できません。
echo [開始] 外向き https:%FUNNEL_PORT% から https://127.0.0.1:%VIEW_PORT% へ転送します。
echo この窓を閉じる（またはCtrl+C）と公開を停止します。
echo.

"%TS%" funnel --https=%FUNNEL_PORT% https+insecure://127.0.0.1:%VIEW_PORT%

echo.
echo [停止] 公開を終了しました。
pause
