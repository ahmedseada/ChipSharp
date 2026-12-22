using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A DFPlayer Mini on a serial port: an MP3 and WAV player with its own SD card slot and a 3 W amplifier for one speaker
/// (DFRobot's module, Flyron's FN-M16P and the many boards made like it). <see cref="Uart.Open(int, int, int, int)"/> the port at the
/// module's 9600 baud, make one with the port's number, <see cref="Open"/> it, then play:
/// <code>
/// Uart.Open(1, tx: 4, rx: 5, baud: 9600);        // GPIO 4 through 1 kohm to the module's RX, GPIO 5 to its TX
/// var player = new DfPlayer(port: 1);
/// if (player.Open())                              // waits until the module has read its card
/// {
///     player.Volume(15);                          // 0 to 30
///     player.PlayMp3(1);                          // the file 0001.mp3 of the card's folder MP3
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// The protocol as Flyron's "FN-M16P Embedded MP3 Audio Module Datasheet" V1.0 has it (the module DFRobot sells as the
/// DFPlayer Mini; the document is in DFRobot's own library, https://github.com/DFRobot/DFRobotDFPlayerMini, doc): 9600
/// baud, 8N1; every message, each way, is ten bytes (3.1): 0x7E, the version 0xFF, the length 6, a command, whether an
/// answer is wanted, a 16-bit parameter with its high byte first, a 16-bit checksum and 0xEF. The checksum makes the six
/// bytes from the version to the parameter add up to 0 with it (3.2): the datasheet's own message for "track 1" is
/// 7E FF 06 03 00 00 01 FE F7 EF. A message received with any other start, version, length, checksum or end is dropped.
/// </para>
/// <para>
/// Each command asks for an answer: the module says 0x41 when it took the command (3.5.3), 0x40 and a number when
/// something is wrong (3.5.4). A command says true for the first, within 500 ms; false, with <see cref="Error"/> saying
/// why, for the second or for no answer. That a file is not there may come after the module has taken the command: then
/// the command said true and <see cref="Poll"/> gives <see cref="DfPlayerEvent.Failed"/>. <see cref="Poll"/> gives what
/// the module says on its own too: a track's end (0x3C, 0x3D), a card put in or taken out (0x3A, 0x3B).
/// </para>
/// <para>
/// After power-up the module reads its card for 500 to 1500 ms and then says which it found (0x3F, 3.5.1); commands
/// sent before that are ignored and disturb it. So <see cref="Open"/> first only listens, for up to 2 s, and asks (0x3F)
/// only when nothing came: the module was on already, as after a reset of the board alone.
/// </para>
/// <para>
/// Tracks in the card's top folder are numbered in the order they were copied to the card, not by name (1. of the
/// datasheet's introduction to files); the folders whose files are found by the number their names start with are safer:
/// <see cref="PlayMp3"/> (the folder MP3, files 0001 to 3000), <see cref="PlayFolder"/> (folders 01 to 99, files 001 to
/// 255) and <see cref="PlayLargeFolder"/> (folders 01 to 15, files 0001 to 3000).
/// </para>
/// <para>
/// The module takes 3.2 to 5 V on VCC; its RX and TX are 3.3 V logic (2., the pin table). From a 5 V board such as the
/// Uno, and against noise from any other, 1 kohm in series with its RX. Its speaker outputs go to a speaker and never
/// to GND. On the Uno the one serial port is the console's too, so a program with a player there prints nothing.
/// </para>
/// <para>
/// A struct of 16 bytes, no heap: nothing allocates and nothing stops the program; a track, folder or volume out of range says
/// false and sends nothing (<see cref="DfPlayerError.Argument"/>). Every wait ends: a command's after 500 ms,
/// <see cref="Open"/>'s after its listening time and 500 ms more. They wait with the program, so an interrupt handler
/// cannot call them.
/// </para>
/// <para>
/// How far it is proven: <see cref="DfPlayerCore{TLine}"/> runs on the simulated Pico (rp2040js) with a model of the
/// module written from the datasheet (tools/rp2040-sim/devices/dfplayer.mjs). It has not been tried with a real module,
/// and the boards sold as DFPlayers carry several makers' chips, some of which are known to answer differently.
/// </para>
/// </remarks>
public struct DfPlayer
{
    private DfPlayerCore<SerialLine> _core;

    /// <summary>The player on UART <paramref name="port"/>, which <see cref="Uart.Open(int, int, int, int)"/> has opened at 9600 baud. Nothing is sent yet.</summary>
    public DfPlayer(int port) => _core = new DfPlayerCore<SerialLine>(new SerialLine(port));

    /// <summary>
    /// Waits until the module is ready: up to <paramref name="milliseconds"/> for what it says after power-up, then it is
    /// asked. True when it answered and has a card (or a USB stick) to play from; false when it did not answer
    /// (<see cref="DfPlayerError.NoAnswer"/>) or has none (<see cref="DfPlayerError.NoSource"/>).
    /// </summary>
    public bool Open(int milliseconds = 2000) => _core.Open(milliseconds);

    /// <summary>What the module can play from, as it last said: a card, a USB stick.</summary>
    public readonly DfPlayerSources Sources => _core.Sources;

    /// <summary>Why the last command or question failed; <see cref="DfPlayerError.None"/> when it did not.</summary>
    public readonly DfPlayerError Error => _core.Error;

    /// <summary>Plays track <paramref name="track"/> (1 to 3000) of the card's top folder, counted in the order the files were copied there.</summary>
    public bool Play(int track) => _core.Play(track);

    /// <summary>Plays file <paramref name="track"/> (1 to 3000) of the folder MP3: its name starts with those four digits (0001.mp3).</summary>
    public bool PlayMp3(int track) => _core.PlayMp3(track);

    /// <summary>
    /// Plays file <paramref name="track"/> (1 to 255; its name starts with those three digits: 001.mp3) of folder
    /// <paramref name="folder"/> (1 to 99, named 01 to 99).
    /// </summary>
    public bool PlayFolder(int folder, int track) => _core.PlayFolder(folder, track);

    /// <summary>
    /// Plays file <paramref name="track"/> (1 to 3000; its name starts with those four digits: 0001.mp3) of folder
    /// <paramref name="folder"/> (1 to 15, named 01 to 15).
    /// </summary>
    public bool PlayLargeFolder(int folder, int track) => _core.PlayLargeFolder(folder, track);

    /// <summary>
    /// Plays file <paramref name="track"/> (1 to 3000: 0001.mp3) of the folder ADVERT over what is playing, which goes on
    /// after it where it was. Only while a track plays: otherwise it fails (<see cref="DfPlayerError.Insertion"/>).
    /// </summary>
    public bool Announce(int track) => _core.Announce(track);

    /// <summary>Ends an announcement (<see cref="Announce"/>) early: the track under it goes on.</summary>
    public bool EndAnnouncement() => _core.EndAnnouncement();

    /// <summary>Plays the next track.</summary>
    public bool Next() => _core.Next();

    /// <summary>Plays the track before.</summary>
    public bool Previous() => _core.Previous();

    /// <summary>Holds the track where it is; <see cref="Resume"/> goes on.</summary>
    public bool Pause() => _core.Pause();

    /// <summary>Goes on after <see cref="Pause"/>.</summary>
    public bool Resume() => _core.Resume();

    /// <summary>Stops playing.</summary>
    public bool Stop() => _core.Stop();

    /// <summary>The loudness, 0 (silent) to 30.</summary>
    public bool Volume(int level) => _core.Volume(level);

    /// <summary>The module's equalizer.</summary>
    public bool Equalizer(DfPlayerEqualizer setting) => _core.Equalizer(setting);

    /// <summary>Plays track <paramref name="track"/> (1 to 3000) of the top folder over and over.</summary>
    public bool RepeatTrack(int track) => _core.RepeatTrack(track);

    /// <summary>Plays the files of folder <paramref name="folder"/> (1 to 99) over and over.</summary>
    public bool RepeatFolder(int folder) => _core.RepeatFolder(folder);

    /// <summary>Plays every track of the top folder over and over (true), or ends that (false).</summary>
    public bool RepeatAll(bool on) => _core.RepeatAll(on);

    /// <summary>Repeats the track that plays now (true), or ends that (false).</summary>
    public bool RepeatCurrent(bool on) => _core.RepeatCurrent(on);

    /// <summary>Plays the card's tracks in a random order.</summary>
    public bool Shuffle() => _core.Shuffle();

    /// <summary>
    /// Plays from <paramref name="source"/> from now on, the card or the USB stick, and wakes the module from
    /// <see cref="Sleep"/>. It waits 200 ms more, which the module takes to read it (3.6.4).
    /// </summary>
    public bool Use(DfPlayerSources source) => _core.Use(source);

    /// <summary>Sends the module to sleep; <see cref="Use"/> wakes it.</summary>
    public bool Sleep() => _core.Sleep();

    /// <summary>Starts the module afresh and waits until it is ready again, as <see cref="Open"/> does.</summary>
    public bool Reset() => _core.Reset();

    /// <summary>What the module is doing, asked of it now; <see cref="DfPlayerState.Unknown"/> when it does not answer.</summary>
    public DfPlayerState State => _core.State;

    /// <summary>The loudness the module has, 0 to 30, asked of it now; -1 when it does not answer.</summary>
    public int CurrentVolume => _core.CurrentVolume;

    /// <summary>The number of the track it is at, in the order of the files on the card, asked of it now; -1 when it does not answer.</summary>
    public int CurrentTrack => _core.CurrentTrack;

    /// <summary>How many tracks the card's (or the stick's) top folder has, asked of it now; -1 when it does not answer.</summary>
    public int Tracks => _core.Tracks;

    /// <summary>How many files folder <paramref name="folder"/> (1 to 99) has; -1 when the module does not answer or the folder is empty.</summary>
    public int TracksIn(int folder) => _core.TracksIn(folder);

    /// <summary>How many folders the card (or the stick) has, asked of it now; -1 when the module does not answer.</summary>
    public int Folders => _core.Folders;

    /// <summary>
    /// What the module has said on its own since the last call, without waiting: call it often. <paramref name="value"/> is
    /// the track that ended, the <see cref="DfPlayerSources"/> that came or went, or the <see cref="DfPlayerError"/> of
    /// what failed; 0 for <see cref="DfPlayerEvent.None"/>.
    /// </summary>
    public DfPlayerEvent Poll(out int value) => _core.Poll(out value);

    /// <summary>
    /// Sends any command of the module's datasheet (3.3.1, 1 to 26) with its <paramref name="parameter"/> (0 to 65535), for
    /// one that has no member here: true when the module took it.
    /// </summary>
    public bool Command(int command, int parameter = 0) => _core.Command(command, parameter);

    /// <summary>Asks any question of the module's datasheet (3.3.2, 63 to 79): the answer's 16-bit value, or -1.</summary>
    public int Query(int question, int parameter = 0) => _core.Query(question, parameter);
}

/// <summary>Where a <see cref="DfPlayer"/> plays from: <see cref="DfPlayer.Sources"/> has each one that is there.</summary>
[Flags]
public enum DfPlayerSources
{
    /// <summary>Nothing to play from.</summary>
    None = 0,

    /// <summary>A USB stick on the module's USB pins.</summary>
    Usb = 1,

    /// <summary>The SD card in the module's slot.</summary>
    Card = 2,

    /// <summary>A PC on the module's USB pins, which has the card as a drive.</summary>
    Computer = 4,
}

/// <summary>The sound of a <see cref="DfPlayer"/>.</summary>
public enum DfPlayerEqualizer
{
    /// <summary>As the file is.</summary>
    Normal = 0,

    /// <summary>Pop.</summary>
    Pop = 1,

    /// <summary>Rock.</summary>
    Rock = 2,

    /// <summary>Jazz.</summary>
    Jazz = 3,

    /// <summary>Classic.</summary>
    Classic = 4,

    /// <summary>Bass.</summary>
    Bass = 5,
}

/// <summary>What a <see cref="DfPlayer"/> is doing.</summary>
public enum DfPlayerState
{
    /// <summary>It did not answer.</summary>
    Unknown = -1,

    /// <summary>Stopped.</summary>
    Stopped = 0,

    /// <summary>Playing.</summary>
    Playing = 1,

    /// <summary>Paused.</summary>
    Paused = 2,

    /// <summary>Asleep: <see cref="DfPlayer.Use"/> wakes it.</summary>
    Asleep = 3,
}

/// <summary>What a <see cref="DfPlayer"/> said on its own.</summary>
public enum DfPlayerEvent
{
    /// <summary>Nothing.</summary>
    None = 0,

    /// <summary>A track ended; the value is its number, in the order of the files on the card.</summary>
    Finished = 1,

    /// <summary>A card or a USB stick was put in; the value is which (<see cref="DfPlayerSources"/>).</summary>
    Inserted = 2,

    /// <summary>A card or a USB stick was taken out; the value is which (<see cref="DfPlayerSources"/>).</summary>
    Removed = 3,

    /// <summary>What a command started failed; the value is why (<see cref="DfPlayerError"/>).</summary>
    Failed = 4,

    /// <summary>The module started again (its power dipped); the value is what it can play from (<see cref="DfPlayerSources"/>).</summary>
    Restarted = 5,
}

/// <summary>Why a <see cref="DfPlayer"/>'s command failed: the module's own numbers (its datasheet's 3.5.4), and three of the driver's.</summary>
public enum DfPlayerError
{
    /// <summary>Nothing failed.</summary>
    None = 0,

    /// <summary>The module is still starting.</summary>
    Busy = 1,

    /// <summary>The module is asleep.</summary>
    Asleep = 2,

    /// <summary>The module received a message that was cut short.</summary>
    Serial = 3,

    /// <summary>The module received a message whose checksum was wrong.</summary>
    Checksum = 4,

    /// <summary>The track's number is above what there is.</summary>
    OutOfRange = 5,

    /// <summary>There is no such track, or the folder is empty.</summary>
    NotFound = 6,

    /// <summary>An announcement, while nothing plays.</summary>
    Insertion = 7,

    /// <summary>The card cannot be read, or was taken out.</summary>
    Card = 8,

    /// <summary>The module went to sleep.</summary>
    Sleeping = 10,

    /// <summary>The module did not answer in time: its wiring, its power, or a board whose chip never answers.</summary>
    NoAnswer = 256,

    /// <summary>The module answered, and has neither a card nor a USB stick.</summary>
    NoSource = 257,

    /// <summary>A track, folder, volume or option out of range: nothing was sent.</summary>
    Argument = 258,
}

/// <summary>
/// The logic of <see cref="DfPlayer"/> over any <see cref="ISerialLine"/>: the messages, their checksums, the answers and
/// what the module says on its own. <see cref="DfPlayer"/> runs it over a <see cref="SerialLine"/>; a test on .NET runs it
/// over a fake module. Its members do what <see cref="DfPlayer"/>'s say.
/// </summary>
/// <remarks>
/// ChipSharp compiles it for each line type as a template, with no heap and no boxing (<c>where TLine : struct</c>).
/// </remarks>
public struct DfPlayerCore<TLine> where TLine : struct, ISerialLine
{
    // a message's fixed bytes (datasheet, 3.1)
    private const int Start = 0x7E;
    private const int Version = 0xFF;
    private const int Length = 6;
    private const int End = 0xEF;

    // the commands (3.3.1)
    private const int NextTrack = 0x01;
    private const int PreviousTrack = 0x02;
    private const int PlayTrack = 0x03;
    private const int VolumeLevel = 0x06;
    private const int EqualizerSetting = 0x07;
    private const int RepeatOne = 0x08;
    private const int Device = 0x09;
    private const int SleepMode = 0x0A;
    private const int Restart = 0x0C;
    private const int Continue = 0x0D;
    private const int Hold = 0x0E;
    private const int FolderTrack = 0x0F;
    private const int RepeatEvery = 0x11;
    private const int Mp3Track = 0x12;
    private const int Insert = 0x13;
    private const int LargeFolderTrack = 0x14;
    private const int InsertEnd = 0x15;
    private const int StopAll = 0x16;
    private const int RepeatInFolder = 0x17;
    private const int Random = 0x18;
    private const int RepeatThis = 0x19;

    // what the module says on its own (3.5) and its answers (3.3.2)
    private const int PluggedIn = 0x3A;
    private const int PulledOut = 0x3B;
    private const int UsbTrackEnded = 0x3C;
    private const int CardTrackEnded = 0x3D;
    private const int Online = 0x3F;
    private const int Problem = 0x40;
    private const int Taken = 0x41;
    private const int Status = 0x42;
    private const int VolumeNow = 0x43;
    private const int UsbTracks = 0x47;           // the card's: one more
    private const int UsbTrackNow = 0x4B;         // the card's: one more
    private const int FolderTracks = 0x4E;
    private const int FolderCount = 0x4F;

    // the waits, in microseconds
    private const int AnswerTime = 500_000;
    private const int AfterProblem = 100_000;     // for the 0x41 of this command, when the 0x40 was of the one before
    private const int DeviceTime = 200_000;       // the module's, after it was told what to play from (3.6.4)

    private TLine _line;
    private ushort _value;                        // the message's parameter, as its bytes come
    private ushort _sum;                          // of its bytes so far
    private ushort _eventValue;
    private ushort _error;
    private byte _at;                             // how many of its bytes have come
    private byte _command;
    private byte _event;
    private byte _sources;
    private byte _source;                         // which it plays from: 1 or 2

    /// <summary>The logic over <paramref name="line"/>: nothing is sent until <see cref="Open"/>.</summary>
    public DfPlayerCore(TLine line) => _line = line;

    /// <inheritdoc cref="DfPlayer.Sources"/>
    public readonly DfPlayerSources Sources => (DfPlayerSources)_sources;

    /// <inheritdoc cref="DfPlayer.Error"/>
    public readonly DfPlayerError Error => (DfPlayerError)_error;

    /// <inheritdoc cref="DfPlayer.Open"/>
    public bool Open(int milliseconds = 2000)
    {
        _sources = 0;
        var listening = milliseconds <= 0 ? 0 : milliseconds > 60_000 ? 60_000_000 : milliseconds * 1000;
        if (!Answer(Online, listening))
        {
            // nothing on its own: it was on before the program
            Send(Online, 0, answer: false);
            if (!Answer(Online, AnswerTime))
            {
                return false;
            }
        }

        _event = 0;
        return Found();
    }

    /// <inheritdoc cref="DfPlayer.Play"/>
    public bool Play(int track) => Ranged(PlayTrack, track, 1, 3000);

    /// <inheritdoc cref="DfPlayer.PlayMp3"/>
    public bool PlayMp3(int track) => Ranged(Mp3Track, track, 1, 3000);

    /// <inheritdoc cref="DfPlayer.PlayFolder"/>
    public bool PlayFolder(int folder, int track) =>
        folder < 1 || folder > 99 || track < 1 || track > 255
            ? Refused()
            : Command(FolderTrack, folder << 8 | track);

    /// <inheritdoc cref="DfPlayer.PlayLargeFolder"/>
    public bool PlayLargeFolder(int folder, int track) =>
        folder < 1 || folder > 15 || track < 1 || track > 3000
            ? Refused()
            : Command(LargeFolderTrack, folder << 12 | track);

    /// <inheritdoc cref="DfPlayer.Announce"/>
    public bool Announce(int track) => Ranged(Insert, track, 1, 3000);

    /// <inheritdoc cref="DfPlayer.EndAnnouncement"/>
    public bool EndAnnouncement() => Command(InsertEnd);

    /// <inheritdoc cref="DfPlayer.Next"/>
    public bool Next() => Command(NextTrack);

    /// <inheritdoc cref="DfPlayer.Previous"/>
    public bool Previous() => Command(PreviousTrack);

    /// <inheritdoc cref="DfPlayer.Pause"/>
    public bool Pause() => Command(Hold);

    /// <inheritdoc cref="DfPlayer.Resume"/>
    public bool Resume() => Command(Continue);

    /// <inheritdoc cref="DfPlayer.Stop"/>
    public bool Stop() => Command(StopAll);

    /// <inheritdoc cref="DfPlayer.Volume"/>
    public bool Volume(int level) => Ranged(VolumeLevel, level, 0, 30);

    /// <inheritdoc cref="DfPlayer.Equalizer"/>
    public bool Equalizer(DfPlayerEqualizer setting) => Ranged(EqualizerSetting, (int)setting, 0, 5);

    /// <inheritdoc cref="DfPlayer.RepeatTrack"/>
    public bool RepeatTrack(int track) => Ranged(RepeatOne, track, 1, 3000);

    /// <inheritdoc cref="DfPlayer.RepeatFolder"/>
    public bool RepeatFolder(int folder) => Ranged(RepeatInFolder, folder, 1, 99);

    /// <inheritdoc cref="DfPlayer.RepeatAll"/>
    public bool RepeatAll(bool on) => Command(RepeatEvery, on ? 1 : 0);

    /// <inheritdoc cref="DfPlayer.RepeatCurrent"/>
    public bool RepeatCurrent(bool on) => Command(RepeatThis, on ? 0 : 1);       // the module's way round: 0 is on (3.6.13)

    /// <inheritdoc cref="DfPlayer.Shuffle"/>
    public bool Shuffle() => Command(Random);

    /// <inheritdoc cref="DfPlayer.Use"/>
    public bool Use(DfPlayerSources source)
    {
        if (!Ranged(Device, (int)source, 1, 2))
        {
            return false;
        }

        _source = (byte)source;
        _line.Wait(DeviceTime);
        return true;
    }

    /// <inheritdoc cref="DfPlayer.Sleep"/>
    public bool Sleep() => Command(SleepMode);

    /// <inheritdoc cref="DfPlayer.Reset"/>
    public bool Reset()
    {
        // it may start again before it answers, so its answer is not waited for: what it says once it is ready is
        Send(Restart, 0, answer: false);
        return Open();
    }

    /// <inheritdoc cref="DfPlayer.State"/>
    public DfPlayerState State
    {
        get
        {
            // the device in the high byte (0x10: asleep), what it does in the low one (3.7.2)
            var status = Query(Status);
            return status < 0 ? DfPlayerState.Unknown
                : status >> 8 == 0x10 ? DfPlayerState.Asleep
                : (status & 0xFF) <= 2 ? (DfPlayerState)(status & 0xFF)
                : DfPlayerState.Unknown;
        }
    }

    /// <inheritdoc cref="DfPlayer.CurrentVolume"/>
    public int CurrentVolume => Query(VolumeNow);

    /// <inheritdoc cref="DfPlayer.CurrentTrack"/>
    public int CurrentTrack => Query(_source == 1 ? UsbTrackNow : UsbTrackNow + 1);

    /// <inheritdoc cref="DfPlayer.Tracks"/>
    public int Tracks => Query(_source == 1 ? UsbTracks : UsbTracks + 1);

    /// <inheritdoc cref="DfPlayer.TracksIn"/>
    public int TracksIn(int folder)
    {
        if (folder < 1 || folder > 99)
        {
            Refused();
            return -1;
        }

        return Query(FolderTracks, folder);
    }

    /// <inheritdoc cref="DfPlayer.Folders"/>
    public int Folders => Query(FolderCount);

    /// <inheritdoc cref="DfPlayer.Poll"/>
    public DfPlayerEvent Poll(out int value)
    {
        // at most the port's buffer full, so that a line that never falls quiet cannot hold the program here
        for (var count = 0; count < 256 && _event == 0; count++)
        {
            var next = _line.ReadByte();
            if (next < 0)
            {
                break;
            }

            if (Feed(next))
            {
                Note();
            }
        }

        var what = (DfPlayerEvent)_event;
        value = _event == 0 ? 0 : _eventValue;
        _event = 0;
        return what;
    }

    /// <inheritdoc cref="DfPlayer.Command"/>
    public bool Command(int command, int parameter = 0)
    {
        if (command < 1 || command > 0x1A || (uint)parameter > 0xFFFF)
        {
            return Refused();
        }

        Send(command, parameter, answer: true);
        return Answer(Taken, AnswerTime);
    }

    /// <inheritdoc cref="DfPlayer.Query"/>
    public int Query(int question, int parameter = 0)
    {
        if (question < Online || question > FolderCount || (uint)parameter > 0xFFFF)
        {
            Refused();
            return -1;
        }

        Send(question, parameter, answer: false);
        return Answer(question, AnswerTime) ? _value : -1;
    }

    private bool Ranged(int command, int parameter, int least, int most) =>
        parameter < least || parameter > most ? Refused() : Command(command, parameter);

    private bool Refused()
    {
        _error = (ushort)DfPlayerError.Argument;
        return false;
    }

    /// <summary>The sources the module has just named (its 0x3F): true when it can play from one, the card first, as it does (3.5.4).</summary>
    private bool Found()
    {
        _sources = (byte)(_value & 7);
        _source = (byte)((_sources & 2) != 0 ? 2 : 1);
        if ((_sources & 3) != 0)
        {
            return true;
        }

        _error = (ushort)DfPlayerError.NoSource;
        return false;
    }

    /// <summary>Sends one message; what had come before it is read first, so that no old answer passes for this one's.</summary>
    private void Send(int command, int parameter, bool answer)
    {
        for (var count = 0; count < 256; count++)
        {
            var old = _line.ReadByte();
            if (old < 0)
            {
                break;
            }

            if (Feed(old))
            {
                Note();
            }
        }

        var sum = Version + Length + command + (answer ? 1 : 0) + (parameter >> 8) + (parameter & 0xFF);
        _line.WriteByte(Start);
        _line.WriteByte(Version);
        _line.WriteByte(Length);
        _line.WriteByte((byte)command);
        _line.WriteByte((byte)(answer ? 1 : 0));
        _line.WriteByte((byte)(parameter >> 8));
        _line.WriteByte((byte)parameter);
        _line.WriteByte((byte)(-sum >> 8));
        _line.WriteByte((byte)-sum);
        _line.WriteByte(End);
    }

    /// <summary>
    /// Waits for the message <paramref name="wanted"/>, at most <paramref name="microseconds"/>: true with its value in
    /// _value; false with the reason in _error. What else the module says meanwhile is kept for <see cref="Poll"/>.
    /// </summary>
    private bool Answer(int wanted, int microseconds)
    {
        var from = _line.Microseconds();
        var limit = (uint)microseconds;
        _error = (ushort)DfPlayerError.NoAnswer;
        while (true)
        {
            var next = _line.ReadByte();
            if (next >= 0 && Feed(next))
            {
                if (_command == wanted)
                {
                    if (_error != (ushort)DfPlayerError.NoAnswer)
                    {
                        // a problem and then this command's answer: the problem was of the command before
                        _event = (byte)DfPlayerEvent.Failed;
                        _eventValue = _error;
                    }

                    _error = 0;
                    return true;
                }

                if (_command == Problem)
                {
                    _error = _value;
                    limit = (uint)(_line.Microseconds() - from) + AfterProblem;
                    continue;
                }

                Note();
            }

            if ((uint)(_line.Microseconds() - from) >= limit)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Takes the next byte of what the module sends: true when it ends a message that is whole and whose checksum is
    /// right, then in _command and _value. A byte that does not fit starts the search for the next message.
    /// </summary>
    private bool Feed(int value)
    {
        var fits = true;
        switch (_at)
        {
            case 0:
                fits = value == Start;
                _sum = 0;
                break;
            case 1:
                fits = value == Version;
                _sum += (ushort)value;
                break;
            case 2:
                fits = value == Length;
                _sum += (ushort)value;
                break;
            case 3:
                _command = (byte)value;
                _sum += (ushort)value;
                break;
            case 7:
                _sum += (ushort)(value << 8);
                break;
            case 8:
                _sum += (ushort)value;
                fits = _sum == 0;
                break;
            case 9:
                _at = 0;
                return value == End;
            default:                              // 4: whether an answer is wanted; 5 and 6: the parameter
                _value = (ushort)(_value << 8 | value);
                _sum += (ushort)value;
                break;
        }

        if (fits)
        {
            _at++;
        }
        else
        {
            _at = (byte)(value == Start ? 1 : 0);
            _sum = 0;
        }

        return false;
    }

    /// <summary>Keeps what the module said on its own for <see cref="Poll"/>, the newest in place of an older one.</summary>
    private void Note()
    {
        var what = _command switch
        {
            UsbTrackEnded or CardTrackEnded => DfPlayerEvent.Finished,
            PluggedIn => DfPlayerEvent.Inserted,
            PulledOut => DfPlayerEvent.Removed,
            Problem => DfPlayerEvent.Failed,
            Online => DfPlayerEvent.Restarted,
            _ => DfPlayerEvent.None,
        };
        if (what == DfPlayerEvent.None)
        {
            return;                               // an answer that came too late
        }

        if (what == DfPlayerEvent.Inserted)
        {
            _sources |= (byte)(_value & 7);
        }
        else if (what == DfPlayerEvent.Removed)
        {
            _sources &= (byte)~_value;
        }
        else if (what == DfPlayerEvent.Restarted)
        {
            _sources = (byte)(_value & 7);
        }

        _event = (byte)what;
        _eventValue = _value;
    }
}
