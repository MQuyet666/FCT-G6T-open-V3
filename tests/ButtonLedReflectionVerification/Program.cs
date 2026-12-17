using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Text.Json.Nodes;
using FCT.G6T.Application.Interfaces;
using FCT.G6T.Domain.Models;
using FCT.G6T.Infrastructure.Camera;
using FCT.G6T.Infrastructure.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
var cfg=args[0];
var source=JsonNode.Parse(File.ReadAllText(cfg))!;
Check(source["Devices"]!["button"]!["ButtonLedTest"]!["MaxOffBrightPixels"]!.GetValue<int>()==60,"production OFF pixel threshold is 60");
var timeouts=JsonNode.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[0]))!,"appsettings.json")))!;
Check(timeouts["TestTimeouts"]!["LedDetectTimeoutSeconds"]!.GetValue<int>()==3,"production LED timeout remains 3 seconds");
source["Devices"]!["button"]!["ButtonLedTest"]!["SaveRoi2DebugImages"]=false;
cfg=Path.Combine(AppContext.BaseDirectory,"reflection-settings.json");
File.WriteAllText(cfg,source.ToJsonString());
// ROI3 needs room outside the 8-pixel color ring for the contrast sample.
var rois=new[]{new Rectangle(0,0,20,20),new Rectangle(20,0,20,20),new Rectangle(40,0,28,28)};
var frameWidth=rois.Max(roi=>roi.Right);
var frameHeight=rois.Max(roi=>roi.Bottom);
var regions=rois.Select(r=>new RoiRegion(r.X,r.Y,r.Width,r.Height)).ToArray();
var blue=Color.FromArgb(50,170,240); var red=Color.FromArgb(240,30,30); var yellow=Color.FromArgb(173,161,131);
using var good=Image("good"); using var diffuse=Image("diffuse"); using var scattered=Image("scattered");
using var low=Image("low"); using var lowContrast=Image("lowContrast"); using var white=Image("white");
using var wrong=Image("wrong"); using var dark=new Bitmap(frameWidth,frameHeight); using var stuck=Image("stuck");
var preview=new FakePreview();
var service=Detector(cfg,preview);
Check(service.GetButtonPreviewRoiStates(good,rois).All(v=>v),"real clustered LED cores accepted; yellow core ring accepted");
foreach(var (bmp,label) in new[]{(diffuse,"diffuse reflection"),(scattered,"disconnected spots"),(low,"dim core"),(lowContrast,"low contrast"),(white,"white light")})
{
    var state=service.GetButtonPreviewRoiStates(bmp,rois);
    Check(!state[0] && !state[2],label+" rejected for Blue and Red");
    Check(state[1],label+": Yellow remains accepted");
}
Check(!service.GetButtonPreviewRoiStates(wrong,rois)[1],"wrong red in Yellow ROI rejected");
using(var fullHalo=Image("fullHalo"))
{
 Check(service.GetButtonPreviewRoiStates(fullHalo,rois).All(v=>v),"colored halo fills ROI but local core contrast still passes");
 await Sequence("full ROI halo with white core ON then OFF",true,[fullHalo,fullHalo,dark,dark,dark]);
}
foreach(var kind in new[]{"wrongRing","noSurround"})
{
 using var sample=Image(kind);
 var state=service.GetButtonPreviewRoiStates(sample,rois);
 Check(!state[0] && !state[2],kind+" rejected even with global expected color dominant");
}
await Sequence("one frame with all colors followed by 3 OFF passes",true,[good,dark,dark,dark]);
using var offWithResidual=OffFrameWithResidual(59,51,29);
await Sequence("OFF tolerates the residual pixels seen in the jig log",true,[good,offWithResidual,offWithResidual,offWithResidual]);
using var aboveOffThreshold=OffFrameWithResidual(61,0,0);
await Sequence("61 bright pixels in one ROI block OFF",false,[good,aboveOffThreshold,aboveOffThreshold,aboveOffThreshold]);
await VerifyOffPreviewAsync();
using var blueOnly=SingleLedFrame(0);
using var yellowOnly=SingleLedFrame(1);
await Sequence("each LED can be detected once in a different frame",true,
 [stuck,dark,blueOnly,dark,yellowOnly,dark,dark,dark]);
await Sequence("repeated red frames cannot substitute for missing yellow",false,
 [stuck,stuck,blueOnly,dark,dark,dark], expectedDetail:"Chua nhan LED sang dung mau: ROI2=Yellow.");
await Sequence("OFF frames before the final ON detection do not count",false,
 [stuck,blueOnly,dark,dark,dark,yellowOnly,dark,dark]);
await Sequence("reflections never qualify as ON",false,[diffuse,diffuse,dark,dark,dark]);
await Sequence("stuck red fails OFF",false,[good,good,stuck,stuck,stuck]);
await Sequence("2 OFF insufficient",false,[good,good,dark,dark]);
await Sequence("OFF must be consecutive",false,[good,good,dark,dark,stuck,dark]);
source["Devices"]!["button"]!["ButtonLedTest"]!["BlueReflectionFilter"]!["MinCorePixels"]=17;
var stricter=Path.Combine(AppContext.BaseDirectory,"reflection-strict.json");File.WriteAllText(stricter,source.ToJsonString());
var independent=Detector(stricter,new FakePreview()).GetButtonPreviewRoiStates(good,rois);
Check(!independent[0] && independent[1] && independent[2],"Blue threshold independent from Red and Yellow");
source["Devices"]!["button"]!["ButtonLedTest"]!["BlueReflectionFilter"]!["Enabled"]=false;
source["Devices"]!["button"]!["ButtonLedTest"]!["RedReflectionFilter"]!["Enabled"]=false;
var disabled=Path.Combine(AppContext.BaseDirectory,"reflection-disabled.json");File.WriteAllText(disabled,source.ToJsonString());
Check(Detector(disabled,new FakePreview()).GetButtonPreviewRoiStates(diffuse,rois).All(v=>v),"filters can be disabled independently via config");
RingAreaRegression();
void RingAreaRegression()
{
 using var frame=new Bitmap(192,56);
 var largeRois=new[]{new Rectangle(0,0,64,56),new Rectangle(64,0,64,56),new Rectangle(128,0,64,56)};
 for(int y=0;y<56;y++)for(int x=0;x<192;x++)
 {
  var roi=x/64;var local=x%64;
  var c=roi==0?Color.FromArgb(50,170,190):roi==1?yellow:Color.FromArgb(180,30,30);
  if(local==31 && y>=25 && y<=29)c=Color.White;
  if(roi!=1 && local==28 && y==22)c=Color.Black;
  frame.SetPixel(x,y,c);
 }
 Check(service.GetButtonPreviewRoiStates(frame,largeRois).All(v=>v),
  "72-pixel ring passes in large ROI; cluster threshold uses ring rather than full ROI");
 var settings=JsonNode.Parse(File.ReadAllText(cfg))!;
 settings["Devices"]!["button"]!["ButtonLedTest"]!["BlueReflectionFilter"]!["MinClusterRingAreaRatio"]=1.0;
 var path=Path.Combine(AppContext.BaseDirectory,"ring-blue-strict.json");File.WriteAllText(path,settings.ToJsonString());
 var states=Detector(path,new FakePreview()).GetButtonPreviewRoiStates(frame,largeRois);
 Check(!states[0] && states[1] && states[2],"Blue ring area ratio independently rejects partial ring");
 settings["Devices"]!["button"]!["ButtonLedTest"]!["BlueReflectionFilter"]!["MinClusterRingAreaRatio"]=0.25;
 settings["Devices"]!["button"]!["ButtonLedTest"]!["RedReflectionFilter"]!["MinClusterRingAreaRatio"]=1.0;
 path=Path.Combine(AppContext.BaseDirectory,"ring-red-strict.json");File.WriteAllText(path,settings.ToJsonString());
 states=Detector(path,new FakePreview()).GetButtonPreviewRoiStates(frame,largeRois);
 Check(states[0] && states[1] && !states[2],"Red ring area ratio independently rejects partial ring");
 foreach(var name in new[]{"BlueReflectionFilter","RedReflectionFilter"})
  ((JsonObject)settings["Devices"]!["button"]!["ButtonLedTest"]![name]!).Remove("MinClusterRingAreaRatio");
 path=Path.Combine(AppContext.BaseDirectory,"ring-legacy.json");File.WriteAllText(path,settings.ToJsonString());
 Check(Detector(path,new FakePreview()).GetButtonPreviewRoiStates(frame,largeRois).All(v=>v),"legacy ratio fallback also measures actual ring area");
}
await YellowCoreRegression();
async Task YellowCoreRegression()
{
 using var yellowRing=YellowSample("yellowRing");
 Check(service.GetButtonPreviewRoiStates(yellowRing,rois).All(v=>v),"ROI2 yellow near core passes despite more red across whole ROI");
 await Sequence("local yellow ring once then 3 OFF",true,[yellowRing,dark,dark,dark]);
 foreach(var kind in new[]{"red","orange","farYellow","scatteredYellow","noCore","globalYellowWrongRing","white"})
 {
  using var frame=YellowSample(kind);
  var states=service.GetButtonPreviewRoiStates(frame,rois);
  Check(states[0] && !states[1] && states[2],"ROI2 rejects "+kind+" without affecting ROI1/ROI3");
 }
 using(var staticCore=new Bitmap(frameWidth,frameHeight))
 {
  for(int y=8;y<=11;y++)for(int x=28;x<=31;x++)staticCore.SetPixel(x,y,Color.White);
  await Sequence("static white baseline cannot seed a new yellow core",false,[yellowRing,yellowRing,dark,dark,dark],staticCore);
 }
 using var swappedRed=YellowSample("red");
 await Sequence("wrong red with white core fails complete flow",false,[swappedRed,swappedRed,dark,dark,dark]);
 using var far=YellowSample("farYellow");
 await Sequence("yellow far from red core fails complete flow",false,[far,far,dark,dark,dark]);
 var settings=JsonNode.Parse(File.ReadAllText(cfg))!;
 settings["Devices"]!["button"]!["ButtonLedTest"]!["YellowCoreDetection"]!["MinClusterPixels"]=129;
 var path=Path.Combine(AppContext.BaseDirectory,"yellow-cluster-strict.json");File.WriteAllText(path,settings.ToJsonString());
 var strict=Detector(path,new FakePreview()).GetButtonPreviewRoiStates(yellowRing,rois);
 Check(strict[0] && !strict[1] && strict[2],"yellow cluster minimum is configurable independently");
 settings["Devices"]!["button"]!["ButtonLedTest"]!["YellowCoreDetection"]!["MinClusterPixels"]=10;
 settings["Devices"]!["button"]!["ButtonLedTest"]!["YellowCoreDetection"]!["MinCorePixels"]=17;
 path=Path.Combine(AppContext.BaseDirectory,"yellow-core-strict.json");File.WriteAllText(path,settings.ToJsonString());
 Check(!Detector(path,new FakePreview()).GetButtonPreviewRoiStates(yellowRing,rois)[1],"yellow core minimum is configurable");
 settings["Devices"]!["button"]!["ButtonLedTest"]!["YellowCoreDetection"]!["MinCorePixels"]=5;
 settings["Devices"]!["button"]!["ButtonLedTest"]!["YellowCoreDetection"]!["MinYellowRingRatio"]=1.0;
 path=Path.Combine(AppContext.BaseDirectory,"yellow-ratio-strict.json");File.WriteAllText(path,settings.ToJsonString());
 using var mixed=YellowSample("mixedRing");
 Check(service.GetButtonPreviewRoiStates(mixed,rois)[1] &&
  !Detector(path,new FakePreview()).GetButtonPreviewRoiStates(mixed,rois)[1],"yellow local ratio is configurable");
 settings["Devices"]!["button"]!["ButtonLedTest"]!["YellowCoreDetection"]!["ColorRingWidthPixels"]=0;
 path=Path.Combine(AppContext.BaseDirectory,"yellow-invalid.json");File.WriteAllText(path,settings.ToJsonString());
 Check(!Detector(path,new FakePreview()).GetButtonPreviewRoiStates(yellowRing,rois)[1],"invalid yellow config fails closed");
 ((JsonObject)settings["Devices"]!["button"]!["ButtonLedTest"]!).Remove("YellowCoreDetection");
 path=Path.Combine(AppContext.BaseDirectory,"yellow-legacy.json");File.WriteAllText(path,settings.ToJsonString());
 using var noCore=YellowSample("noCore");
 Check(Detector(path,new FakePreview()).GetButtonPreviewRoiStates(noCore,rois)[1] &&
  !Detector(path,new FakePreview()).GetButtonPreviewRoiStates(yellowRing,rois)[1],"missing new config preserves legacy whole-ROI scoring");
}
Bitmap YellowSample(string kind)
{
 var b=(Bitmap)good.Clone();
 for(int y=0;y<20;y++)for(int x=0;x<20;x++)
 {
  var core=x>=8&&x<=11&&y>=8&&y<=11;
  var ring=x>=4&&x<=15&&y>=4&&y<=15&&!core;
  var c=red;
  if(kind=="yellowRing" || kind=="mixedRing")c=ring?yellow:red;
  if(kind=="mixedRing" && x==4 && y==4)c=red;
  if(kind=="farYellow")c=x<4?yellow:red;
  if(kind=="scatteredYellow")c=ring && x%3==0 && y%3==0?yellow:red;
  if(kind=="globalYellowWrongRing")c=ring?red:yellow;
  if(kind=="orange")c=Color.FromArgb(235,130,30);
  if(kind=="noCore")c=yellow;
  if(kind=="white")c=Color.White;
  if(core && kind!="noCore")c=Color.White;
  b.SetPixel(x+20,y,c);
 }
 return b;
}
await Diagnostics();
async Task Diagnostics()
{
 var diagnosticSource=JsonNode.Parse(File.ReadAllText(cfg))!;
 diagnosticSource["Devices"]!["button"]!["ButtonLedTest"]!["SaveRoi2DebugImages"]=true;
 var diagnosticCfg=Path.Combine(AppContext.BaseDirectory,"diagnostic-settings.json");
 File.WriteAllText(diagnosticCfg,diagnosticSource.ToJsonString());
 var camera=new FakePreview();var detector=Detector(diagnosticCfg,camera);
 var powered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
 var progress=new CaptureProgress();
 var task=detector.DetectButtonLedColorsAsync(regions[0],regions,TimeSpan.FromMilliseconds(350),progress,
 startPowerOn:()=>{powered.SetResult();return Task.FromResult(new TestStepResult{StepName="Power",IsPassed=true});});
 camera.Emit(dark);await powered.Task.WaitAsync(TimeSpan.FromSeconds(1));
 camera.Emit(wrong);camera.Emit(dark);
 var result=await task;
 Check(!result.IsPassed,"wrong ROI2 remains FAIL with diagnostic saving enabled");
 var log=progress.Messages.Last(s=>s.StartsWith("[INFO] LED ROI Detect - anh goc, anh cat"));
 var directory=log.Substring(log.IndexOf(": ")+2);
 var all=JsonNode.Parse(File.ReadAllText(Path.Combine(directory,"all-rois-diagnostics.json")))!;
 Check(all["Rois"]!.AsArray().Count==3,"aggregate diagnostics contains all three ROIs");
 for(int i=0;i<3;i++)
 {
  var json=JsonNode.Parse(File.ReadAllText(Path.Combine(directory,$"roi{i+1}-diagnostics.json")))!;
  Check(json["Roi"]!["X"]!.GetValue<int>()==rois[i].X,"ROI coordinates saved "+(i+1));
  Check(json["Off"]!["Source"]!.GetValue<string>()=="BeforePowerOn","baseline retained "+(i+1));
  var bright=json["Brightest"]!;
  Check(bright["UsesOffBaseline"]!.GetValue<bool>() && bright["BrightThreshold"]!.GetValue<int>()==20,
    "measurement context saved "+(i+1));
  foreach(var phase in new[]{"Off","Brightest"})
  {
    var capture=json[phase]!;
    using var full=new Bitmap(Path.Combine(directory,capture["File"]!.GetValue<string>()));
    using var crop=new Bitmap(Path.Combine(directory,capture["CropFile"]!.GetValue<string>()));
    Check(full.Width==frameWidth && full.Height==frameHeight && crop.Size==rois[i].Size &&
     crop.GetPixel(10,10)==full.GetPixel(rois[i].X+10,10),"full image and exact crop "+(i+1)+" "+phase);
  }
  Check(bright["MeanRgb"]!=null && bright["MaxRgb"]!=null,"RGB statistics saved "+(i+1));
  var reflection=bright["Reflection"]!.GetValue<string>();
  Check(i==1 ? reflection.Contains("YellowCore=FAIL") && !reflection.Contains("Reflection=") : reflection.Contains("Reflection=PASS"),"separate Yellow core diagnostics and Blue/Red filters "+(i+1));
  if(i==1)Check(bright["DominantColor"]!.GetValue<string>()=="None","red in ROI2 fails the yellow core check");
 }
}
LedDetectionService Detector(string path,FakePreview camera)=>new(camera,null,new JsonLedColorThresholdProvider(path),NullLogger<LedDetectionService>.Instance);
void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("OK: "+label);}
Bitmap Image(string kind)
{
 var b=new Bitmap(frameWidth,frameHeight);
 for(int roiIndex=0;roiIndex<rois.Length;roiIndex++)
 {
  var roi=rois[roiIndex];
  var isRed=roiIndex==2;
  var centerOffset=(roi.Width-20)/2;
  var halfHalo=isRed?6:4;
  var color=roiIndex==0?blue:roiIndex==1?yellow:red;
  for(int y=roi.Top;y<roi.Bottom;y++)for(int x=roi.Left;x<roi.Right;x++)
  {
   var localX=x-roi.Left-centerOffset;
   var localY=y-roi.Top-centerOffset;
   var isCore=localX>=8 && localX<=11 && localY>=8 && localY<=11;
   if(roiIndex==1)
   {
    if(kind=="stuck")continue;
    b.SetPixel(x,y,isCore?Color.White:kind=="wrong"?red:yellow);
    continue;
   }
   if(kind=="stuck"&&!isRed)continue;
   if(kind=="fullHalo" || kind=="wrongRing" || kind=="noSurround")
   {
    var background=isRed?Color.FromArgb(255,30,30):Color.FromArgb(50,170,255);
    var wrongRingInset=isRed?1:5;
    if(kind=="noSurround")
      b.SetPixel(x,y,localX==localY || localX==19-localY?Color.White:background);
    else if(isCore)b.SetPixel(x,y,Color.White);
    else if(kind=="wrongRing" && localX>=wrongRingInset && localX<20-wrongRingInset &&
      localY>=wrongRingInset && localY<20-wrongRingInset)b.SetPixel(x,y,isRed?blue:red);
    else b.SetPixel(x,y,background);
    continue;
   }
   if(kind=="diffuse")b.SetPixel(x,y,color);
   else if(kind=="white")b.SetPixel(x,y,Color.White);
   else if(kind=="scattered"){if(localX%2==0&&localY%2==0)b.SetPixel(x,y,color);}
   else if((kind=="good" || kind=="wrong" || kind=="stuck") && isCore)
       b.SetPixel(x,y,Color.White);
   else if(localX>=10-halfHalo && localX<10+halfHalo && localY>=10-halfHalo && localY<10+halfHalo)
       b.SetPixel(x,y,kind=="low"?(isRed?Color.FromArgb(180,30,30):Color.FromArgb(50,160,190)):color);
   else if(kind=="lowContrast")b.SetPixel(x,y,Color.FromArgb(230,230,230));
  }
 }
 return b;
}
Bitmap SingleLedFrame(int roiIndex)
{
 var frame=(Bitmap)good.Clone();
 using var graphics=Graphics.FromImage(frame);
 for(int i=0;i<rois.Length;i++)
  if(i!=roiIndex)graphics.FillRectangle(Brushes.Black,rois[i]);
 return frame;
}
Bitmap OffFrameWithResidual(params int[] counts)
{
 var frame=(Bitmap)dark.Clone();
 var residualColor=Color.FromArgb(0,0,31);
 for(int i=0;i<rois.Length;i++)
  for(int pixel=0;pixel<counts[i];pixel++)
   frame.SetPixel(rois[i].X+pixel%rois[i].Width,rois[i].Y+pixel/rois[i].Width,residualColor);
 return frame;
}
async Task VerifyOffPreviewAsync()
{
 var camera=new FakePreview();
 var detector=Detector(cfg,camera);
 var powered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
 var offPhase=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
 var progress=new CaptureProgress(message=>
 {
  if(message.StartsWith("[ROI]",StringComparison.Ordinal) &&
     message.Contains("ON_SEEN=3/3, OFF=0/3, Phase=ON",StringComparison.Ordinal))
   offPhase.TrySetResult();
 });
 var task=detector.DetectButtonLedColorsAsync(regions[0],regions,TimeSpan.FromSeconds(3),progress,
  startPowerOn:()=>{powered.SetResult();return Task.FromResult(new TestStepResult{StepName="Power",IsPassed=true});});
 camera.Emit(dark);
 await powered.Task.WaitAsync(TimeSpan.FromSeconds(1));
 Check(detector.GetButtonPreviewRoiStates(aboveOffThreshold,rois).All(value=>!value),
  "preview uses color recognition before the OFF phase");
 camera.Emit(good);
 await offPhase.Task.WaitAsync(TimeSpan.FromSeconds(1));
 Check(detector.GetButtonPreviewRoiStates(aboveOffThreshold,rois).SequenceEqual(new[]{true,false,false}),
  "OFF preview flags the one ROI that exceeds the test limit");
 Check(detector.GetButtonPreviewRoiStates(offWithResidual,rois).All(value=>!value),
  "OFF preview shows all three as off when their residual pixels are within the limit");
 camera.Emit(aboveOffThreshold);
 camera.Emit(offWithResidual);
 camera.Emit(offWithResidual);
 camera.Emit(offWithResidual);
 var result=await task;
 Check(result.IsPassed && result.Message.Contains("OFF=3/3"),"OFF preview shares the test criterion for three OFF frames");
 Check(detector.GetButtonPreviewRoiStates(aboveOffThreshold,rois).All(value=>!value),
  "preview returns to color recognition after the LED test");
}
async Task Sequence(string label,bool expected,Bitmap[] images,Bitmap? baseline=null,string? expectedDetail=null)
{
 var camera=new FakePreview();var detector=Detector(cfg,camera);var powered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
 var task=detector.DetectButtonLedColorsAsync(regions[0],regions,TimeSpan.FromMilliseconds(350),null,
 startPowerOn:()=>{powered.SetResult();return Task.FromResult(new TestStepResult{StepName="Power",IsPassed=true});});
 camera.Emit(baseline ?? dark);await powered.Task.WaitAsync(TimeSpan.FromSeconds(1));foreach(var img in images)camera.Emit(img);
 var result=await task;
 Check(result.IsPassed==expected && (expectedDetail is null || result.Message.Contains(expectedDetail)),
  label+" result="+result.IsPassed);
}
sealed class FakePreview:ICameraPreviewAppService
{
 public event EventHandler<BitmapFrameReadyEventArgs>? FrameReady{add{}remove{}}
 public event EventHandler<FrameReadyEventArgs>? RawFrameReady;
 public bool IsRunning=>true;public void StartPreview(){}public void StopPreview(){}
 public Task<Bitmap> CaptureFrameAsync()=>throw new NotSupportedException();
 public void Emit(Bitmap bmp)
 {
  var stride=bmp.Width*3;var raw=new byte[stride*bmp.Height];
  for(int y=0;y<bmp.Height;y++)for(int x=0;x<bmp.Width;x++){var c=bmp.GetPixel(x,y);var i=y*stride+x*3;raw[i]=c.B;raw[i+1]=c.G;raw[i+2]=c.R;}
  RawFrameReady?.Invoke(this,new FrameReadyEventArgs{CaptureTimestamp=Stopwatch.GetTimestamp(),Frame=new CameraFrame{Bgr24Data=raw,Width=bmp.Width,Height=bmp.Height,Stride=stride}});
 }
}

sealed class CaptureProgress(Action<string>? observe=null):IProgress<string>
{
 public System.Collections.Generic.List<string> Messages {get;}=new();
 public void Report(string message)
 {
  Messages.Add(message);
  observe?.Invoke(message);
 }
}
