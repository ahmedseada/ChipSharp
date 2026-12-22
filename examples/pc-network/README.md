# pc-network

The network clients of `ChipSharp.Components` on the PC: a page from a web server (`HttpClient`), messages through an MQTT server (`MqttClient`), and the date and time from a time server (`Sntp`). The program is built for the PC itself, the target `host`, and runs as an .exe, so it needs no board. The same C# is for a board with a network.

```
http://127.0.0.1:8080/: 200
  Content-Type: text/html; charset=utf-8
  Content-Length: 25
<html><h1>Hello</h1></html>
25 bytes
Ten seconds of MQTT: publish to chipsharp/ from elsewhere to see it here
  chipsharp/count: 0
  chipsharp/hello: hi
  chipsharp/count: 1
Goodbye
```

**It asks only the servers you name** in the lines at the top of `Program.cs`; `""` leaves one out. As it is, it asks a web server and an MQTT server on this PC, and no time server. Nothing is encrypted: use servers of your own, and no password that is used anywhere else.

## Servers to try it with

- **A web server** on port 8080 of this PC, in a folder with an `index.html`. With Node.js: `npx http-server -a 127.0.0.1 -p 8080`. With Python: `python -m http.server 8080 --bind 127.0.0.1`.
- **An MQTT server** on port 1883, for example [Eclipse Mosquitto](https://mosquitto.org): `mosquitto -p 1883`. Without a settings file it takes programs of the same PC only. Then, while the example runs, from another window: `mosquitto_pub -t chipsharp/hello -m hi`.
- **A time server**: many routers are one, and the address is the router's (`ipconfig` shows it as the default gateway). Your internet provider may have one too. Ask a public one only now and then: `docs/components/network-protocols.md` has the rules.

A server that is not there is an answer too, after about 2 seconds, the time Windows takes for a closed port of its own:

```
No answer from http://127.0.0.1:8080: Network Refused
```

## Build and run

In this folder, after `dotnet build -c Release` of the repository:

```
dotnet build -c Release
chipsharp build bin\Release\net10.0\PcNetwork.dll
chipsharp-output\host\PcNetwork.exe
```

## On a board

The three clients work over any network part. On an ESP32-S3 or an ESP32 the program first joins your Wi-Fi with `Wifi.Connect`, and the rest stays; `chipsharp check` says whether the target has `Net` yet. Give each device its own `ClientId`.
