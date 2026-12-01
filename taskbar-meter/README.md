# CPU・GPU メーター

Windows 10 22H2／11（x64）のタスクバー右端に、CPUとGPUの使用率・温度を表示します。値は約2秒ごとに更新されます。

## 使い方

1. 配布用ZIPを展開して `TaskbarMeter.exe` を起動します。.NETの追加インストールは不要です。
2. 通知領域に4つのアイコンが表示されます。隠れている場合は「^」を開き、各アイコンを時計の横にドラッグします。
3. `C` はCPU、`G` はGPU、`%` は使用率、`°` は摂氏温度です。右クリックで数値の一覧を確認できます。GPUを複数検出している場合は、表示するGPUも切り替えられます。

取得できない値は「—」で表示されます。センサーの対応は機種とドライバーによって異なります。CPU温度の取得にPawnIOが必要な機種では、公式版をインストールしてアプリを管理者として再起動してください。 [PawnIO](https://pawnio.eu/)

## ビルド

.NET 10 SDKが入った環境で、このフォルダーから実行します。

```sh
dotnet publish TaskbarMeter.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true
```

実行ファイルは `bin/Release/net10.0-windows/win-x64/publish/TaskbarMeter.exe` に出力されます。

センサーの読み取りにはLibreHardwareMonitorLib 0.9.6を使っています。 [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/tree/v0.9.6)
