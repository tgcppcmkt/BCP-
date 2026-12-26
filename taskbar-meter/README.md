# 温度見守りくん

Windows 10 22H2／11（x64）の通知領域に、CPUとGPUの使用率を1つのアイコンで表示します。約1秒ごとに更新します。

## 起動と表示

1. `温度見守りくん.exe` を起動します。アイコンが隠れていたら、時計の横の「^」を開いてドラッグします。
2. アイコンにマウスを重ねると、CPU・GPUの使用率と温度をまとめて確認できます。
3. 左クリックすると、CPUとGPUの使用率、現在温度、最高温度、最低温度を2行にまとめた小窓が開きます。小窓は移動でき、作業中も表示されます。もう一度クリックするか「×」で小窓を閉じられます。
4. 右クリックでアプリを終了できます。複数のGPUを検出すると、表示対象も選べます。

Windows 11では、小窓と右クリックメニューがWindowsのアプリモード（ライト／ダーク）に合います。起動中にWindowsの設定を切り替えると、配色が自動で変わります。
通知領域のアイコンの背景はタスクバーに対応するWindowsモード（ライト／ダーク）に合います。アイコンのC／Gと使用率バー、小窓のCPU／GPUの見出しは、起動中もWindowsのアクセントカラーに合わせて変わります。読みやすさのため、必要に応じてアクセントカラーの明るさを調整します。

最高温度と最低温度は、起動後に取得した温度を、CPUは取得元ごと、GPUは機器ごとに集計した値です。取得できなかった値は集計から除きます。アプリを再起動すると集計をやり直します。

## CPU温度が「—」のとき

小窓の「CPU温度を確認」をクリックすると、そのPCで確認できた情報と対処方法が表示されます。

Intel Core i5-11400は、CPU内蔵の温度センサーに対応しています。CPUの温度を直接読むには、対応するPawnIOドライバーと管理者権限が必要です。PawnIOのインストールまたは更新が案内されたら、公式サイトから入手してください。インストール後はアプリを起動し直します。 [PawnIO公式サイト](https://pawnio.eu/)

CPU内蔵センサーが読めず、対応するマザーボードにCPU温度センサーがある場合は、小窓に測定値と取得元（「CPUソケット」など）が表示されます。

権限が足りないときは、メーターのアイコンを右クリックして「管理者として再起動」を選び、Windowsの確認画面で許可します。

## GitHubからの更新・ビルド

.NET 10 SDKをインストールしたWindows PCで次の手順を使えます。

1. 起動中の旧版を右クリックして「終了」を選びます。
2. 最新のソースZIPを新しいフォルダーに展開し、`taskbar-meter` 内の `Build.cmd` をダブルクリックします。
3. 成功すると `publish` フォルダーが開きます。`温度見守りくん.exe` をダブルクリックして起動します。

同じビルドをコマンドから実行する場合は、このフォルダーで次を実行します。

```sh
dotnet publish TaskbarMeter.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
```

センサーの取得にはLibreHardwareMonitorLib 0.9.6を使っています。 [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/tree/v0.9.6)
