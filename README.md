# AOG Bogballe Bridge
## Section control for Bogballe spreaders

The Bridge listens to the speed, section and machine configuration PGNs broadcast by AgOpenGPS, and sends them to the spreader over RS232 using the [Bogballe serial protocol](https://dam.bogballe.com/dmm3bwsv3/AssetStream.aspx?mediaformatid=10061&destinationid=10016&assetid=3488).

This should work with all 3 Bogballe spreader controllers: TOTZ, ZURF and UNIQ. If you have any compatibility issues, please let me know.

## Instructions for use

You will need a USB -> RS232 adapter and null modem cable to connect to the port on TOTZ/ZURF/UNIQ.

1. Download the latest `AOG-Bogballe-Bridge-vX.X.X-win-x64.zip` from the [Releases](https://github.com/charlesquick/AOG-Bogballe-Bridge/releases) page and extract it anywhere. There is nothing to install and .NET is bundled, so Python is no longer needed.
2. Run `AOG-Bogballe-Bridge.exe`. Windows Firewall may ask you to allow it the first time it runs - allow it, as the Bridge listens for UDP on port `8888`.
3. Select your COM port from the drop-down. Press **Refresh** if you plug the adapter in after starting the Bridge. To run without a spreader connected, select **AOG Simulator (UDP)** instead.
4. Load your vehicle in AgOpenGPS. The width and section settings are sent automatically over the network to the Bridge and saved.

The simulator option waits for live AgOpenGPS UDP traffic on port `8888`, processes it through the same bridge logic, and shows the virtual calibrator's latest received command. It does not generate mock data or send anything to a serial port. Its blue status light distinguishes it from a physical COM connection.

This fixed fallback behavior is intended for UNIQ calibrators: any device that does not acknowledge AppRat will receive the legacy command. When connected to a physical calibrator, the Bridge polls the documented `rDC` command to display its set application rate; this readback is not simulated.

Note that the Bridge will only accept machine configurations with 2, 4 or 8 sections.

The window shows:

- **UDP** status light - green when data is arriving from AgIO; the output light is green for an open COM port and blue for the virtual simulator
- Live speed, width, shapefile target rate, and the set application rate read back from the Bogballe calibrator. Speed is received in tenths of a km/h, shown to one decimal place, and sent at that same precision; small display differences from AgOpenGPS can be due to its rounding or display update timing.
- The machine configuration received from AgOpenGPS
- Variable-rate control samples each AgOpenGPS section's share of the toolbar width and averages the selected DBF rates. If part of the toolbar briefly extends beyond map coverage, uncovered portions use the covered mean for that section, the nearest currently covered section rate, or that section's last valid rate. The numeric target stays visible in orange while a fallback is active; a concise warning appears in Live data. Section on/off control remains with AgOpenGPS. Rate updates are sent as the calculated target changes; the map shows the GPS reference point and toolbar line when heading and dimensions are available.
- The map colors rate values on a continuous dark-green-to-green, light-green, yellow, orange, red, and dark-red gradient from the selected field's minimum to maximum. Intermediate values receive interpolated colors.
- AOG Fix2Fix heading is preferred; when absent, the Bridge estimates course from moving GPS positions and retains the last estimated course while GPS fixes remain fresh (for example, when stationary). A heading is needed before the toolbar can be placed; if none has been received yet, the status explains that AOG heading or GPS movement is needed. Rate control requires a valid heading and at least one valid rate-map value under the toolbar. Uncovered portions use available section rates or cached last valid rates; section on/off control remains with AgOpenGPS.
- **GPS-to-toolbar offset (m)** can be saved in the live-data panel; positive values place the toolbar behind the GPS point. It defaults to 0 m because AOG does not provide this offset in the UDP data used by the Bridge.
- The commanded on/off state of each section and its requested target rate. The calibrator set-rate readback is global.
- The **Tools** menu can start and stop operational CSV recording, request a calibrator set-rate readback, or export a recorded CSV to GeoPackage or Shapefile. Recording writes up to two position samples per second from valid GPS updates (including while stationary) and adds timestamped event rows when section states, requested rates, section targets, machine configuration, or the calibrator set-rate readback change. Samples retain the latest readback and its timestamp and age. Logging is user-started and the save location is selected explicitly.
- GIS exports contain point features for CSV sample and event rows that have valid GPS coordinates, using WGS 84 / EPSG:4326. Attribute names and values retain their meanings; Shapefile field names use short DBF-compatible names. A Shapefile export creates the `.shp`, `.shx`, `.dbf`, `.prj`, `.cpg`, and a `.txt` note file. These are point observations.
- The **Help** menu includes a short QGIS Shapefile guide and a link to this full README.

### Opening a Shapefile in QGIS

1. In **Tools**, choose **Export operational CSV to Shapefile...**, select the recorded operational CSV, then choose the destination `.shp` filename.
2. The default option creates a folder named after the Shapefile and places the `.shp`, `.shx`, `.dbf`, `.prj`, `.cpg`, and `.txt` files together inside it. Uncheck the option to save the files directly in the selected folder.
3. In QGIS, choose **Layer > Add Layer > Add Vector Layer**, browse to the `.shp` file, and select **Add**. You can also drag the `.shp` file into QGIS.

The exported layer uses WGS 84 (EPSG:4326) and contains GPS sample and state-change points with valid coordinates.

Select **Minimal display** to switch to an always-on-top status bar showing speed, width, active sections, and target rate when shapefile rate control is active. Use **Tools > Minimal display text size** in the full window to choose Small, Medium, or Large (the previous size); the choice and bar position are saved in the current user's registry. The maximize button is on the left. The bar initially appears centered on the primary screen; drag it to reposition. Select the maximize button or press **Esc** to return to the normal display.

The COM port and machine configuration are saved automatically in your Windows user profile, so there is no config file to edit.

If communication with AgIO is lost for more than 1.5 seconds, the Bridge turns off spreading (speed 0, all sections off) until data returns.

### AgOpenGPS Setup

Your tool in AgOpenGPS should be set to use 8 sections, however 2 or 4 section configurations are also supported. Each section width is read from AgOpenGPS individually, so sections do not need to be the same size.

AgOpenGPS 5.7 or newer is required. You will see a warning if an older version is detected.

Enable UDP in AgIO, and if you don't already have an ethernet-based autosteer system, see the section below.

The tool distance back from the axle should be `distance from headstock to axle + 80cm`. Set turn on/off delays to `0`

The ZURF or TOTZ box will then calculate its own turn-on delay based on forward speed, number of sections active, etc.


### Network Setup

AgIO broadcasts to the subnet set in its Ethernet settings (`192.168.5` by default). The guidance PC must have a network adapter with an address on that subnet, otherwise the broadcasts never reach the Bridge and the UDP light stays red.

If your guidance PC does not already have a network connection on that subnet, then follow these steps to enable UDP comms:

- Create a virtual loopback adapter as per [this guide](https://web.archive.org/web/20221114092633/https://consumer.huawei.com/en/support/content/en-us00693656/), and give it a static address on the AgIO subnet (e.g. `192.168.5.10`, mask `255.255.255.0`).

If you have a USB cell modem, the new virtual interface will take priority, despite it being non-routable. To fix this:

- Open `regedit` and navigate to `HKEY_LOCAL_MACHINE\Software\Microsoft\Wcmsvc`

- Create a new Dword called `IgnoreNonRoutableEthernet` and set its value to `1`

- You will also need to go to `HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WcmSvc\Local`

- Create a new Dword `fMinimizeConnections`, set to `0`


### TOTZ/ZURF/UNIQ Setup

- Make sure your Calibrator has been updated to the latest version. See [here](https://www.bogballe.com/fertiliser-spreaders/software/).

- Go to `menu -> speed input`

- Set it to  `Serial / RS232 input`

That's it!

## Troubleshooting

- **UDP light red** - check AgIO is running and its subnet matches one of the PC's network adapters (see Network Setup).
- **Serial light red** - check the adapter is plugged in, press **Refresh** and re-select the COM port. Make sure no other program has the port open.
- **Sections not shown / "Unsupported" config** - set the tool in AgOpenGPS to 2, 4 or 8 equal sections and reload the vehicle.

## Building from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download) on Windows. Open `AOG-Bogballe-Bridge.slnx` in Visual Studio, or build from the command line:

```
dotnet build AOG-Bogballe-Bridge.slnx -c Release
```

To produce the self-contained single-file exe used for releases:

```
dotnet publish AOG-Bogballe-Bridge/AOG-Bogballe-Bridge.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None
```

To create a GitHub release, create and push a version tag. The release workflow builds the tagged source and attaches a self-contained Windows app archive named for the tag, such as `AOG-Bogballe-Bridge-v2.0.1-win-x64.zip`.

```
git tag v2.0.1
git push origin v2.0.1
```

## Legacy Python version

The original Python console script (`main.py`, `config.ini`, the `Development` folder and `AgOpenGPS Bogballe Bridge.exe`) is still in the repository for reference, but is no longer maintained. Please use the v2.0.0+ release instead.

## TODO
The Bridge was re-written as a native Windows app in 2026 (v2.0.0).
There is always more to do, please feedback with any issues or requests.

- Validation of CRC from AOG PGNs
- Validation of acknowledgements from TOTZ
