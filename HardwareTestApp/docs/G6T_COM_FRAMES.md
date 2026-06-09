# G6T COM Frames

## Frame format

```text
1F 2F 3F FF <DIR> <CMD> <DATA...> <BCC>
```

- Header: `1F 2F 3F FF`
- PC -> G6T direction: `00`
- G6T -> PC direction: `01`
- ACK PASS status: `06`
- ACK FAIL status: `15`

## BCC

BCC is XOR from byte index 1 to the last data byte, excluding the first byte `1F`.

Example:

```text
Frame without BCC: 1F 2F 3F FF 00 01 01
BCC = 2F ^ 3F ^ FF ^ 00 ^ 01 ^ 01 = EF
Full frame: 1F 2F 3F FF 00 01 01 EF
```

## PC -> G6T commands

| Name | CMD | Data | Full frame |
| --- | --- | --- | --- |
| Power On | `01` | `01` | `1F 2F 3F FF 00 01 01 EF` |
| Power Off | `01` | `00` | `1F 2F 3F FF 00 01 00 EE` |
| TestButton | `02` | `00` | `1F 2F 3F FF 00 02 00 ED` |
| Set Calib Pin On | `03` | `01` | `1F 2F 3F FF 00 03 01 ED` |
| Set Calib Pin Off | `03` | `00` | `1F 2F 3F FF 00 03 00 EC` |
| Close WDI On | `04` | `01` | `1F 2F 3F FF 00 04 01 EA` |
| Close WDI Off | `04` | `00` | `1F 2F 3F FF 00 04 00 EB` |
| TestButton2 | `05` | `00` | `1F 2F 3F FF 00 05 00 EA` |
| TestButton3 | `06` | `00` | `1F 2F 3F FF 00 06 00 E9` |
| Activate Button | `07` | `00` | `1F 2F 3F FF 00 07 00 E8` |
| UART On Relay 5 | `08` | `05 01` | `1F 2F 3F FF 00 08 05 01 E3` |
| UART Off Relay 5 | `08` | `05 00` | `1F 2F 3F FF 00 08 05 00 E2` |
| ButtonBell1 ON | `08` | `01 01` | `1F 2F 3F FF 00 08 01 01 E7` |
| ButtonBell1 OFF | `08` | `01 00` | `1F 2F 3F FF 00 08 01 00 E6` |
| ButtonBell2 ON | `08` | `02 01` | `1F 2F 3F FF 00 08 02 01 E4` |
| ButtonBell2 OFF | `08` | `02 00` | `1F 2F 3F FF 00 08 02 00 E5` |
| ButtonBell3 ON | `08` | `03 01` | `1F 2F 3F FF 00 08 03 01 E5` |
| ButtonBell3 OFF | `08` | `03 00` | `1F 2F 3F FF 00 08 03 00 E4` |
| Read Input1 Status | `09` | `02` | `1F 2F 3F FF 00 09 02 EF` |
| Read Input2 Status | `09` | `03` | `1F 2F 3F FF 00 09 03 EE` |
| ReadSensorSignal | `0A` | `00` | `1F 2F 3F FF 00 0A 00 E5` |

## ACK response format

```text
1F 2F 3F FF 01 <CMD> <STATUS> <BCC>
```

Examples:

```text
Power On PASS:    1F 2F 3F FF 01 01 06 E9
TestButton FAIL:  1F 2F 3F FF 01 02 15 F9
```

## Input status response

Input status uses command `09`; byte 6 is logic, not ACK status.

```text
Input1 request:  1F 2F 3F FF 00 09 02 EF
Input2 request:  1F 2F 3F FF 00 09 03 EE

Response format: 1F 2F 3F FF 01 09 <logic> <BCC>
logic:
  01 = active
  00 = deactive

Input active example:   1F 2F 3F FF 01 09 01 E7
Input deactive example: 1F 2F 3F FF 01 09 00 E6
```

## ReadSensorSignal (0x0A) - Special Response

**ReadSensorSignal** is a general-purpose command to read sensor signal status from G6T.

**PC Send:**
```text
1F 2F 3F FF 00 0A 00 <BCC>
```
Calculated BCC: `2F ^ 3F ^ FF ^ 00 ^ 0A ^ 00 = E5`
**Full frame:** `1F 2F 3F FF 00 0A 00 E5`

**G6T Receive:**

**⚠️ IMPORTANT:** The response uses **CommandId 0x02 (TestButton)**, NOT 0x0A:

```text
Success: 1F 2F 3F FF 01 02 06 EA  (Status=0x06: SUCCESS)
Failed:  1F 2F 3F FF 01 02 15 FE  (Status=0x15: FAILED)
```

**Why CommandId changes from 0x0A to 0x02?**
- G6T firmware internally treats ReadSensorSignal as a TestButton event
- The response reuses TestButton's CommandId (0x02) for compatibility
- Application must handle this special case by:
  1. Send command with CommandId=0x0A
  2. Wait for response with CommandId=0x02
  3. Check Status byte: 0x06=PASS, 0x15=FAIL

**BCC Calculation for Response:**
- Success: `2F ^ 3F ^ FF ^ 01 ^ 02 ^ 06 = EA`
- Failed: `2F ^ 3F ^ FF ^ 01 ^ 02 ^ 15 = FE`
