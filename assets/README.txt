アイコン置き場
- icon-source.svg : 元の絵（仮のアイコン）。
- BatonE2E.ico    : exeのアイコン（16〜256pxの複数サイズ）。ビルド時にexeへ反映される。ファイルがなければ既定のアイコン。
- tray-base.png   : タスクトレイ用の下地（32px）。この右下に状態の色の丸を重ねて描く。
作り直し: rsvg-convert -w 1024 icon-source.svg で大きなPNGにしてから、各サイズへ縮小してICOにまとめる。
