@echo off
chcp 932 >nul
setlocal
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

set "OUT=%TEMP%\funnel_status_%RANDOM%.txt"
"%TS%" funnel status > "%OUT%" 2>&1

echo ===== 現在の状態 =====
findstr /c:"Funnel on" "%OUT%" >nul
if not errorlevel 1 (
  echo [公開中] インターネットへ公開されています。
  echo.
  echo 公開されている外向きポート:
  findstr /c:":443 " "%OUT%" >nul && echo   - 443番
  findstr /c:":8443" "%OUT%" >nul && echo   - 8443番
  findstr /c:":10000" "%OUT%" >nul && echo   - 10000番
  echo.
  echo 公開アドレスと転送先:
  findstr /c:"https://" /c:"proxy" "%OUT%"
  echo.
  echo 止めるには、公開用の窓（funnel_..._start）を閉じてください。
  goto :end
)
findstr /c:"tailnet only" "%OUT%" >nul
if not errorlevel 1 (
  echo [非公開] 外部には公開されていません（自分のTailscale内だけで見える設定が残っています）。
  goto :raw
)
findstr /i /c:"No serve config" "%OUT%" >nul
if not errorlevel 1 (
  echo [非公開] Funnelは動いていません。インターネットへは公開されていません。
  goto :end
)
echo [不明] 状態を判定できませんでした。下の原文を確認してください。

:raw
echo.
echo ----- Tailscaleの原文 -----
type "%OUT%"
echo ---------------------------

:end
del "%OUT%" >nul 2>&1
echo =======================
echo.
pause
