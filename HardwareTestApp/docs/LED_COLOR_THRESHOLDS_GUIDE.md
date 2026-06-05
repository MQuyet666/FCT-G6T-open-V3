# Huong Dan Chinh Nguong Nhan Biet Mau LED

File cau hinh nguong mau:

```text
config/led-color-thresholds.json
```

Khi chay app tu ban build Debug, app doc file:

```text
bin/Debug/net8.0-windows/config/led-color-thresholds.json
```

Neu sua file trong `config/` ma chua build lai, app dang chay co the chua nhan thay doi. Cach chac chan nhat khi test nhanh:

1. Tat app.
2. Sua file trong `bin/Debug/net8.0-windows/config/led-color-thresholds.json`.
3. Mo lai app.

Khi build/publish lai, file trong `config/` se duoc copy sang thu muc output.

## Cau Truc JSON

Moi loai thiet bi co mot bo nguong rieng:

```json
{
  "Devices": {
    "smoke": {},
    "heat": {},
    "button": {},
    "bell": {}
  }
}
```

Moi thiet bi co cac mau:

```json
"Red": {},
"Green": {},
"Blue": {},
"Yellow": {},
"Orange": {}
```

Vi du nguong mau vang cua nut bam:

```json
"button": {
  "Yellow": {
    "RedMin": 130,
    "GreenMin": 100,
    "BlueMax": 170,
    "RedToGreenMin": 0.75,
    "RedToGreenMax": 2.2,
    "GreenToRedMin": 0.45,
    "GreenToRedMax": 1.45,
    "MinRedGreenToBlueRatio": 1.15
  }
}
```

## Y Nghia Thong So

`RedMin`, `GreenMin`, `BlueMin`: gia tri mau toi thieu. Giam gia tri nay de mau de duoc nhan hon.

`RedMax`, `GreenMax`, `BlueMax`: gia tri mau toi da. Tang gia tri nay de mau de duoc nhan hon.

`RedToGreenMin`: yeu cau `Red >= Green * gia_tri`.

`RedToGreenMax`: yeu cau `Red <= Green * gia_tri`.

`GreenToRedMin`: yeu cau `Green >= Red * gia_tri`.

`GreenToRedMax`: yeu cau `Green <= Red * gia_tri`.

`RedToBlueMin`: yeu cau `Red >= Blue * gia_tri`.

`GreenToBlueMin`: yeu cau `Green >= Blue * gia_tri`.

`BlueToRedMin`: yeu cau `Blue >= Red * gia_tri`.

`BlueToGreenMin`: yeu cau `Blue >= Green * gia_tri`.

`MinRedGreenToBlueRatio`: yeu cau mau do va xanh la deu manh hon xanh duong:

```text
min(Red, Green) >= Blue * MinRedGreenToBlueRatio
```

## Cach Chinh Mau Vang Cho Button

Mau vang cua nut bam nam o:

```json
Devices.button.Yellow
```

Neu app chua nhan mau vang:

1. Giam `RedMin`, vi du `130` -> `110`.
2. Giam `GreenMin`, vi du `100` -> `80`.
3. Tang `BlueMax`, vi du `170` -> `200`.
4. Giam `MinRedGreenToBlueRatio`, vi du `1.15` -> `1.0`.

Vi du rat de nhan mau vang:

```json
"Yellow": {
  "RedMin": 110,
  "GreenMin": 80,
  "BlueMax": 200,
  "RedToGreenMin": 0.6,
  "RedToGreenMax": 2.6,
  "GreenToRedMin": 0.35,
  "GreenToRedMax": 1.7,
  "MinRedGreenToBlueRatio": 1.0
}
```

Neu bi nhan nham mau do/cam thanh vang:

1. Giam `RedToGreenMax`, vi du `2.2` -> `1.7`.
2. Tang `GreenToRedMin`, vi du `0.45` -> `0.6`.
3. Giam `BlueMax`, vi du `170` -> `130`.
4. Tang `MinRedGreenToBlueRatio`, vi du `1.15` -> `1.5`.

Vi du chat hon:

```json
"Yellow": {
  "RedMin": 160,
  "GreenMin": 130,
  "BlueMax": 130,
  "RedToGreenMin": 0.8,
  "RedToGreenMax": 1.7,
  "GreenToRedMin": 0.6,
  "GreenToRedMax": 1.35,
  "MinRedGreenToBlueRatio": 1.5
}
```

## Cach Test Sau Khi Chinh

1. Sua file JSON.
2. Tat app va mo lai app.
3. Chon dung loai thiet bi, vi du `Button`.
4. Chay test.
5. Xem log dong `[ROI]`.

Vi du log:

```text
[ROI] ROI1=Blue Blink=OK, ROI2=Yellow Blink=WaitingOff, ROI3=Red Blink=OK
```

Neu ROI2 hien `None`, nguong vang van qua chat hoac ROI dang sai vi tri.

Neu ROI2 hien mau khac, can chinh lai nguong mau de tranh nhan nham.

## Luu Y

Config chi duoc load khi app khoi dong. Sau moi lan sua JSON, can tat app va mo lai.

Neu test bang app trong `bin/Debug/net8.0-windows`, hay sua file JSON trong thu muc `bin/Debug/net8.0-windows/config`.

Neu muon thay doi luu lau dai trong source, sua file `config/led-color-thresholds.json`.
