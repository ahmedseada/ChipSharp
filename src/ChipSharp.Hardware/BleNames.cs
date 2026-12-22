namespace ChipSharp.Hardware;

// The Bluetooth SIG's assigned numbers by name, for Ble's overloads that take them, so that a program writes
// BleCompany.Testing, BleService.Battery and BleCharacteristic.BatteryLevel, never 0xFFFF, "180F" or "2A19".
// Source: Bluetooth SIG, Assigned Numbers (https://www.bluetooth.com/specifications/assigned-numbers/), section 7
// (Company Identifiers) and section 3.4 (GATT Services) and 3.8 (Characteristics), as the SIG's public repository
// keeps them: https://bitbucket.org/bluetooth-SIG/public/src/main/assigned_numbers/company_identifiers/company_identifiers.yaml,
// .../assigned_numbers/uuids/service_uuids.yaml and .../assigned_numbers/uuids/characteristic_uuids.yaml (read 2026-12-22).

/// <summary>
/// A company's 16-bit identifier, which the Bluetooth SIG assigns: the first two bytes of a beacon's manufacturer data
/// (<see cref="Ble.Advertise(string, BleCompany, ReadOnlySpan{byte})"/> sends them, the low byte first). Use
/// <see cref="Testing"/> until your company has one of its own; one not named here is <c>(BleCompany)</c> and its
/// number, which the SIG's list gives.
/// </summary>
/// <remarks>
/// The SIG's list has thousands; these are the chip makers whose radios ChipSharp's chips carry, the makers of boards
/// and phones, and a few beacons a scanner shows. Each value is the SIG's (Assigned Numbers, section 7, "Company
/// Identifiers"), its name there in the member's summary.
/// </remarks>
public enum BleCompany : ushort
{
    /// <summary>
    /// 65535, which the SIG keeps for tests before a company has an identifier of its own: not for a product that ships
    /// (Assigned Numbers, section 7, the note on 0xFFFF).
    /// </summary>
    Testing = 0xFFFF,

    /// <summary>Ericsson AB.</summary>
    Ericsson = 0x0000,

    /// <summary>Nokia Mobile Phones.</summary>
    Nokia = 0x0001,

    /// <summary>Intel Corp.</summary>
    Intel = 0x0002,

    /// <summary>IBM Corp.</summary>
    Ibm = 0x0003,

    /// <summary>Toshiba Corp.</summary>
    Toshiba = 0x0004,

    /// <summary>Microsoft.</summary>
    Microsoft = 0x0006,

    /// <summary>Infineon Technologies AG.</summary>
    Infineon = 0x0009,

    /// <summary>Texas Instruments Inc.</summary>
    TexasInstruments = 0x000D,

    /// <summary>Broadcom Corporation (the Pico W's CYW43439 radio is its design, now Infineon's).</summary>
    Broadcom = 0x000F,

    /// <summary>Qualcomm.</summary>
    Qualcomm = 0x001D,

    /// <summary>NXP B.V.</summary>
    Nxp = 0x0025,

    /// <summary>ST Microelectronics.</summary>
    StMicroelectronics = 0x0030,

    /// <summary>Renesas Electronics Corporation.</summary>
    Renesas = 0x0036,

    /// <summary>MediaTek, Inc.</summary>
    MediaTek = 0x0046,

    /// <summary>Apple, Inc. (an iBeacon's identifier).</summary>
    Apple = 0x004C,

    /// <summary>Nordic Semiconductor ASA (the nRF52840's maker).</summary>
    NordicSemiconductor = 0x0059,

    /// <summary>Realtek Semiconductor Corporation.</summary>
    Realtek = 0x005D,

    /// <summary>Polar Electro OY.</summary>
    PolarElectro = 0x006B,

    /// <summary>Samsung Electronics Co. Ltd.</summary>
    Samsung = 0x0075,

    /// <summary>Nike, Inc.</summary>
    Nike = 0x0078,

    /// <summary>Garmin International, Inc.</summary>
    Garmin = 0x0087,

    /// <summary>Bose Corporation.</summary>
    Bose = 0x009E,

    /// <summary>Microchip Technology Inc.</summary>
    Microchip = 0x00CD,

    /// <summary>Google (an Eddystone beacon's maker).</summary>
    Google = 0x00E0,

    /// <summary>Sony Corporation.</summary>
    Sony = 0x012D,

    /// <summary>Cypress Semiconductor.</summary>
    Cypress = 0x0131,

    /// <summary>Amazon.com Services LLC.</summary>
    Amazon = 0x0171,

    /// <summary>Meta Platforms, Inc.</summary>
    Meta = 0x01AB,

    /// <summary>Logitech International SA.</summary>
    Logitech = 0x01DA,

    /// <summary>Telink Semiconductor Co. Ltd.</summary>
    Telink = 0x0211,

    /// <summary>HUAWEI Technologies Co., Ltd.</summary>
    Huawei = 0x027D,

    /// <summary>Robert Bosch GmbH.</summary>
    Bosch = 0x02A6,

    /// <summary>Espressif Systems (Shanghai) Co., Ltd. (the ESP32s' maker).</summary>
    Espressif = 0x02E5,

    /// <summary>Silicon Laboratories.</summary>
    SiliconLabs = 0x02FF,

    /// <summary>Xiaomi Inc.</summary>
    Xiaomi = 0x038F,

    /// <summary>LEGO System A/S.</summary>
    Lego = 0x0397,

    /// <summary>Ruuvi Innovations Ltd. (the RuuviTag beacon's maker).</summary>
    Ruuvi = 0x0499,

    /// <summary>beken.</summary>
    Beken = 0x05F0,

    /// <summary>Particle Industries, Inc.</summary>
    Particle = 0x0662,

    /// <summary>Tile, Inc.</summary>
    Tile = 0x067C,

    /// <summary>Nanjing Qinheng Microelectronics Co., Ltd (WCH, the CH32V003's and CH340's maker).</summary>
    Wch = 0x07D7,

    /// <summary>adafruit industries.</summary>
    Adafruit = 0x0822,

    /// <summary>ARDUINO SA.</summary>
    Arduino = 0x09A3,

    /// <summary>Bouffalo Lab (Nanjing)., Ltd.</summary>
    BouffaloLab = 0x0A38,

    /// <summary>Raspberry Pi.</summary>
    RaspberryPi = 0x1040,
}

/// <summary>
/// A GATT service the Bluetooth SIG defines, by its 16-bit UUID: what a phone's app (nRF Connect, a fitness app)
/// recognizes and shows by name. <see cref="Ble.Characteristic(BleService, BleCharacteristic, BleAccess, int)"/> takes
/// it in place of its UUID as text ("180F").
/// </summary>
/// <remarks>
/// Each value is the SIG's (Assigned Numbers, section 3.4, "GATT Services"). GAP (6144) and GATT (6145) are not here:
/// the radio's stack makes those two itself. A service of your own has a 128-bit UUID, as text
/// (<see cref="Ble.Characteristic(string, string, BleAccess, int)"/>).
/// </remarks>
public enum BleService : ushort
{
    /// <summary>Immediate Alert: a phone makes the device beep or flash now (its <see cref="BleCharacteristic.AlertLevel"/>).</summary>
    ImmediateAlert = 0x1802,

    /// <summary>Link Loss: what the device does when the phone goes out of reach (its <see cref="BleCharacteristic.AlertLevel"/>).</summary>
    LinkLoss = 0x1803,

    /// <summary>Tx Power: the radio's transmit power (its <see cref="BleCharacteristic.TxPowerLevel"/>).</summary>
    TxPower = 0x1804,

    /// <summary>Current Time (its <see cref="BleCharacteristic.CurrentTime"/>).</summary>
    CurrentTime = 0x1805,

    /// <summary>Health Thermometer (its <see cref="BleCharacteristic.TemperatureMeasurement"/>).</summary>
    HealthThermometer = 0x1809,

    /// <summary>
    /// Device Information: the maker, model, serial number and revisions as text
    /// (<see cref="BleCharacteristic.ManufacturerName"/>, <see cref="BleCharacteristic.ModelNumber"/>, ...).
    /// </summary>
    DeviceInformation = 0x180A,

    /// <summary>Heart Rate (its <see cref="BleCharacteristic.HeartRateMeasurement"/>, notified).</summary>
    HeartRate = 0x180D,

    /// <summary>Battery: the charge left, 0 to 100 % (its <see cref="BleCharacteristic.BatteryLevel"/>).</summary>
    Battery = 0x180F,

    /// <summary>Blood Pressure (its <see cref="BleCharacteristic.BloodPressureMeasurement"/>).</summary>
    BloodPressure = 0x1810,

    /// <summary>Human Interface Device: a keyboard, mouse or game pad.</summary>
    HumanInterfaceDevice = 0x1812,

    /// <summary>Running Speed and Cadence (its <see cref="BleCharacteristic.RscMeasurement"/>).</summary>
    RunningSpeedAndCadence = 0x1814,

    /// <summary>Automation IO: digital and analog lines a phone reads and sets.</summary>
    AutomationIO = 0x1815,

    /// <summary>Cycling Speed and Cadence (its <see cref="BleCharacteristic.CscMeasurement"/>).</summary>
    CyclingSpeedAndCadence = 0x1816,

    /// <summary>Cycling Power (its <see cref="BleCharacteristic.CyclingPowerMeasurement"/>).</summary>
    CyclingPower = 0x1818,

    /// <summary>Location and Navigation.</summary>
    LocationAndNavigation = 0x1819,

    /// <summary>
    /// Environmental Sensing: temperature, humidity, pressure and the like (<see cref="BleCharacteristic.Temperature"/>,
    /// <see cref="BleCharacteristic.Humidity"/>, <see cref="BleCharacteristic.Pressure"/>, ...).
    /// </summary>
    EnvironmentalSensing = 0x181A,

    /// <summary>Body Composition.</summary>
    BodyComposition = 0x181B,

    /// <summary>User Data.</summary>
    UserData = 0x181C,

    /// <summary>Weight Scale (its <see cref="BleCharacteristic.WeightMeasurement"/>).</summary>
    WeightScale = 0x181D,

    /// <summary>Pulse Oximeter.</summary>
    PulseOximeter = 0x1822,

    /// <summary>Fitness Machine.</summary>
    FitnessMachine = 0x1826,

    /// <summary>Binary Sensor: a door contact, a motion sensor.</summary>
    BinarySensor = 0x183B,
}

/// <summary>
/// A GATT characteristic the Bluetooth SIG defines, by its 16-bit UUID: a phone's app reads its value in the format the
/// SIG gives it (<see cref="BatteryLevel"/>: one byte, 0 to 100). <see cref="Ble.Characteristic(BleService,
/// BleCharacteristic, BleAccess, int)"/> takes it in place of its UUID as text ("2A19").
/// </summary>
/// <remarks>
/// Each value is the SIG's (Assigned Numbers, section 3.8, "Characteristics"); the format of its value is in the SIG's
/// GATT Specification Supplement. A characteristic of your own has a 128-bit UUID, as text.
/// </remarks>
public enum BleCharacteristic : ushort
{
    /// <summary>Alert Level: 0 none, 1 mild, 2 high (one byte).</summary>
    AlertLevel = 0x2A06,

    /// <summary>Tx Power Level: dBm, -100 to 20 (one signed byte).</summary>
    TxPowerLevel = 0x2A07,

    /// <summary>Battery Level: the charge left, 0 to 100 % (one byte).</summary>
    BatteryLevel = 0x2A19,

    /// <summary>Temperature Measurement (the Health Thermometer's).</summary>
    TemperatureMeasurement = 0x2A1C,

    /// <summary>Temperature Type: where on the body (one byte).</summary>
    TemperatureType = 0x2A1D,

    /// <summary>Intermediate Temperature.</summary>
    IntermediateTemperature = 0x2A1E,

    /// <summary>System ID.</summary>
    SystemId = 0x2A23,

    /// <summary>Model Number String (text).</summary>
    ModelNumber = 0x2A24,

    /// <summary>Serial Number String (text).</summary>
    SerialNumber = 0x2A25,

    /// <summary>Firmware Revision String (text).</summary>
    FirmwareRevision = 0x2A26,

    /// <summary>Hardware Revision String (text).</summary>
    HardwareRevision = 0x2A27,

    /// <summary>Software Revision String (text).</summary>
    SoftwareRevision = 0x2A28,

    /// <summary>Manufacturer Name String (text).</summary>
    ManufacturerName = 0x2A29,

    /// <summary>Current Time.</summary>
    CurrentTime = 0x2A2B,

    /// <summary>Blood Pressure Measurement.</summary>
    BloodPressureMeasurement = 0x2A35,

    /// <summary>Heart Rate Measurement: flags, then beats per minute (notified).</summary>
    HeartRateMeasurement = 0x2A37,

    /// <summary>Body Sensor Location (one byte).</summary>
    BodySensorLocation = 0x2A38,

    /// <summary>Heart Rate Control Point.</summary>
    HeartRateControlPoint = 0x2A39,

    /// <summary>PnP ID.</summary>
    PnpId = 0x2A50,

    /// <summary>RSC Measurement (Running Speed and Cadence).</summary>
    RscMeasurement = 0x2A53,

    /// <summary>CSC Measurement (Cycling Speed and Cadence).</summary>
    CscMeasurement = 0x2A5B,

    /// <summary>PLX Spot-Check Measurement (the Pulse Oximeter's).</summary>
    PlxSpotCheckMeasurement = 0x2A5E,

    /// <summary>PLX Continuous Measurement (the Pulse Oximeter's).</summary>
    PlxContinuousMeasurement = 0x2A5F,

    /// <summary>Cycling Power Measurement.</summary>
    CyclingPowerMeasurement = 0x2A63,

    /// <summary>Cycling Power Feature.</summary>
    CyclingPowerFeature = 0x2A65,

    /// <summary>Elevation: centimetres (three signed bytes, the low byte first).</summary>
    Elevation = 0x2A6C,

    /// <summary>Pressure: tenths of a pascal (four bytes, the low byte first).</summary>
    Pressure = 0x2A6D,

    /// <summary>Temperature: hundredths of a degree Celsius (two signed bytes, the low byte first).</summary>
    Temperature = 0x2A6E,

    /// <summary>Humidity: hundredths of a percent (two bytes, the low byte first).</summary>
    Humidity = 0x2A6F,

    /// <summary>True Wind Speed.</summary>
    TrueWindSpeed = 0x2A70,

    /// <summary>True Wind Direction.</summary>
    TrueWindDirection = 0x2A71,

    /// <summary>UV Index (one byte).</summary>
    UvIndex = 0x2A76,

    /// <summary>Dew Point: degrees Celsius (one signed byte).</summary>
    DewPoint = 0x2A7B,

    /// <summary>Weight Measurement.</summary>
    WeightMeasurement = 0x2A9D,

    /// <summary>Illuminance: hundredths of a lux (three bytes, the low byte first).</summary>
    Illuminance = 0x2AFB,

    /// <summary>CO2 Concentration.</summary>
    Co2Concentration = 0x2B8C,

    /// <summary>VOC Concentration.</summary>
    VocConcentration = 0x2BE7,
}
