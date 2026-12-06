@echo off
chcp 932 >nul
setlocal enabledelayedexpansion
title Tailscale Funnel の現在の状態

rem ============================================================
rem  Tailscale Funnel が今どうなっているかを日本語で表示するだけのバッチです。
rem  設定の変更や停止はしません。
rem  公開用バッチ（funnel_..._start）が動かしている公開は、tailscale funnel status には
rem  出ないことがあるため、動いているtailscaleの実行内容も調べています。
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

set "FG=0"
set "BG=0"
set "N=0"

rem --- 公開用バッチ（窓を開いている間だけ公開する方式）の検出 ---
for /f "usebackq tokens=1,2" %%A in (`powershell -NoProfile -Command "Get-CimInstance Win32_Process | Where-Object { $_.Name -eq 'tailscale.exe' -and $_.CommandLine -like '*funnel*' } | ForEach-Object { if ($_.CommandLine -match '--https=(\d+)\s+(\S+)') { $matches[1] + ' ' + $matches[2] } }"`) do (
  if "!FG!"=="0" (
    echo ===== 現在の状態 =====
    echo [公開中] 公開用バッチによって、インターネットへ公開されています。
    echo 公開されている内容:
  )
  set "FG=1"
  echo    外向き %%A番 → 転送先 %%B
)

rem --- tailscale funnel status（バックグラウンド方式の公開） ---
for /f "usebackq delims=" %%L in (`"%TS%" funnel status 2^>^&1`) do (
  set "L=%%L"
  set /a N+=1
  set "LINE!N!=%%L"
  if not "!L:(Funnel on)=!"=="!L!" set "BG=1"
)

if "!FG!"=="1" (
  echo 止めるには、公開用の窓（funnel_..._start）を閉じてください。
) else if "!BG!"=="1" (
  echo ===== 現在の状態 =====
  echo [公開中] Tailscaleの設定として、インターネットへ公開されています（バックグラウンド方式）。
  echo 公開アドレスと転送先は下の原文を見てください。
) else (
  echo ===== 現在の状態 =====
  echo [非公開] インターネットへは公開されていません。
)
echo.
echo ----- tailscale funnel status の原文 -----
for /l %%I in (1,1,!N!) do echo !LINE%%I!
echo -----------------------------------------
echo.
pause
