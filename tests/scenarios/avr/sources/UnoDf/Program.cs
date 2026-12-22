// A DFPlayer Mini on the Uno's one port at 9600 baud: open it, set the volume, play a track, wait for its end.
using ChipSharp.Components;
using ChipSharp.Hardware;

Uart.Open(0, 1, 0, 9600);
var player = new DfPlayer(port: 0);
var opened = player.Open();
var volume = opened && player.Volume(20);
var played = volume && player.PlayMp3(1);
var finished = 0;
for (var i = 0; i < 300 && played; i++)
{
    var e = player.Poll(out var value);
    if (e == DfPlayerEvent.Finished)
    {
        finished = value;
        break;
    }

    Timing.DelayMilliseconds(10);
}

var tracks = played ? player.Tracks : -1;
Console.WriteLine($"df open {opened} volume {volume} play {played} finished {finished} tracks {tracks} error {(int)player.Error}");
