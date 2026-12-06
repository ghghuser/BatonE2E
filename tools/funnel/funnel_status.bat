@echo off
chcp 932 >nul
setlocal enabledelayedexpansion
title Tailscale Funnel の現在の状態

rem ============================================================
rem  Tailscale Funnel が今どうなっているかを日本語で表示するだけのバッチです。
rem  設定の変更や停止はしません。
rem  このファイルはShift-JIS形式です。メモ帳で編集するときは文字コードを変えずに保存してください。
rem ============================================================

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

set "ON=0"
set "TAILNET=0"
set "NONE=0"
set "P443=0"
set "P8443=0"
set "P10000=0"
set "RAW="
set "N=0"

for /f "usebackq delims=" %%L in (`"%TS%" funnel status 2^>^&1`) do (
  set "L=%%L"
  set /a N+=1
  set "LINE!N!=%%L"
  if not "!L:Funnel on=!"=="!L!" set "ON=1"
  if not "!L:Available on the internet=!"=="!L!" set "ON=1"
  if not "!L:tailnet only=!"=="!L!" set "TAILNET=1"
  if not "!L:No serve config=!"=="!L!" set "NONE=1"
  if not "!L:https://=!"=="!L!" (
    if not "!L::8443=!"=="!L!" (set "P8443=1") else (
      if not "!L::10000=!"=="!L!" (set "P10000=1") else (set "P443=1")
    )
  )
)

echo ===== 現在の状態 =====
if "%ON%"=="1" (
  echo [公開中] インターネットへ公開されています。
  echo.
  echo 公開されている外向きポート:
  if "!P443!"=="1" echo   - 443番
  if "!P8443!"=="1" echo   - 8443番
  if "!P10000!"=="1" echo   - 10000番
  echo.
  echo 止めるには、公開用の窓（funnel_..._start）を閉じてください。
) else if "%TAILNET%"=="1" (
  echo [非公開] 外部には公開されていません（自分のTailscale内だけで見える設定が残っています）。
) else if "%NONE%"=="1" (
  echo [非公開] Funnelは動いていません。インターネットへは公開されていません。
) else (
  echo [不明] 状態を判定できませんでした。下の原文を確認してください。
)
echo.
echo ----- Tailscaleの原文（公開アドレス・転送先もここに出ます） -----
for /l %%I in (1,1,%N%) do echo !LINE%%I!
echo -----------------------------------------------------------------
echo.
pause
