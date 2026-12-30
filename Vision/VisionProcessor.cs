using System;
using OpenCvSharp;
using FischMacroCS.Core;

namespace FischMacroCS.Vision;

public class DetectionResult : IDisposable
{
    public double DetectionLatencyMs { get; internal set; }
    public double FamilyProbeLatencyMs { get; internal set; }
    public string DetectorPath { get; internal set; } = "AGY";
    public bool BarFound { get; set; }
    public int BarLeft { get; set; }
    public int BarRight { get; set; }
    public double BarCenter { get; set; }
    public int BarWidth { get; set; }

    public bool FishFound { get; set; }
    public bool ReelProgressFound { get; set; }
    /// <summary>The reel is running, but the game has taken control of the bar away.</summary>
    public bool ControlStunned { get; set; }
    /// <summary>The reel is on screen even though its bar or fish cannot be read.</summary>
    public bool ReelStillUp { get; set; }
    /// <summary>The bar was read through an effect lying over it, so its new width is real.</summary>
    public bool BarAltered { get; set; }
    /// <summary>The Oppressor's landing spot in this frame, in client pixels.</summary>
    public ParryMark? Parry { get; set; }
    public bool? CatchNotificationFound { get; set; }
    public bool HasLiveReel => FishFound && (BarFound || ReelProgressFound);
    /// <summary>A reel worth taking over. Only the Oppressor's neck can stand in for an unread fish.</summary>
    public bool CanResumeReel => HasLiveReel || BarFound && ReelStillUp;
    public MinigameTheme ResolvedTheme { get; set; } = MinigameTheme.Default;
    public int FishX { get; set; }
    /// <summary>Left and right of the Halibut Harpoon's "!", which belongs inside the control bar.</summary>
    public (double Left, double Right)? RailMark { get; set; }
    /// <summary>The Noiseform's zones in this frame, in client pixels.</summary>
    public IReadOnlyList<NoiseformZone>? Zones { get; set; }
    public double Error => FishFound && BarFound ? (FishX - BarCenter) : 0;

    public Mat? AnnotatedFrame { get; set; }
    public Mat? TakeAnnotatedFrame() { var frame = AnnotatedFrame; AnnotatedFrame = null; return frame; }
    public void Dispose() { AnnotatedFrame?.Dispose(); AnnotatedFrame = null; }
}

public class ShakeDetectionResult
{
    public bool Interrupted { get; set; }
    public bool Found { get; set; }
    public Point Center { get; set; }
    public Rect BoundingBox { get; set; }
    public double ContrastScore { get; set; }
    public Mat? AnnotatedFrame { get; set; }
}

public class CastBarResult
{
    public bool Found { get; set; }
    public double FillPercent { get; set; }
    public int GreenY { get; set; }
    public int WhiteTop { get; set; }
    public int WhiteBottom { get; set; }
    public Rect BarBounds { get; set; }
    public Mat? AnnotatedFrame { get; set; }
}

public class RodDetectionResult
{
    public bool IsEquipped { get; set; }
    public bool HotbarFound { get; set; }
    public bool GeometryConfirmed { get; set; }
    public Rect HotbarBounds { get; set; }
    public Rect SlotBounds { get; set; }
    public Point SlotCenter { get; set; }
    public int ActivePixels { get; set; }
    public double ActiveDensity { get; set; }
    public Mat? AnnotatedFrame { get; set; }
}

public class ToolToggleResult
{
    public bool ToggleDetected { get; set; }
    public double DeltaRatio { get; set; }
    public int ChangedPixels { get; set; }
    public int TotalPixels { get; set; }
    public Rect SlotBounds { get; set; }
    public Mat? AnnotatedFrame { get; set; }
}

public class VisionProcessor
{
    private bool _webweaverHint;
    private bool _ordinaryLayoutHint;
    private bool _duskwireHint;
    private bool _randomRodHint;
    // Last Wishkeeper marker (absolute coordinates) and frames since it was seen.
    private Rect? _wishkeeperMarker;
    private int _wishkeeperMisses;
    private const int WishkeeperHintFrames = 40;
    private bool _oppressorHint, _neverAfterHint, _fallenDivinityHint, _halibutHint, _fairylightHint, _natesBladeHint, _pinionsAriaHint;
    private int _fallenDivinityMissed, _halibutMissed, _fairylightMissed, _natesBladeMissed, _pinionsAriaMissed;
    private double _pinionsAriaAxis; // Row of its rail, with the offset added.
    private double _fallenDivinityHeight;
    // Its white rail resembles the ordinary control bar, so a hidden sword must
    // not hand the reel to the other readers at once.
    private const int FallenDivinityMissesAllowed = 30, HalibutMissesAllowed = 30, FairylightMissesAllowed = 15, NatesBladeMissesAllowed = 15, PinionsAriaMissesAllowed = 30;
    private int _oppressorWidth, _oppressorMissed;
    private bool _oppressorSeen;
    // While the ball hits, the reel can be unreadable for a moment. Its frets
    // look like fish and bars to the other readers, so keep them off it.
    private const int OppressorMissesAllowed = 45;
    private bool _noiseformHint;
    private int _noiseformWidth, _noiseformBarless;
    // Its meter resembles other rods' meters, so it cannot hold the reel for long without the bar.
    private const int NoiseformBarlessAllowed = 45;
    private Rect? _pointedCaptureHint;
    private Rect? _pointedMeterHint;
    private Size _pointedViewport;
    public Rect GetReelCaptureRegion(Rect ordinary,Size viewport)
    {
        if(_pointedViewport!=viewport){_pointedCaptureHint=_pointedMeterHint=null;_webweaverHint=_ordinaryLayoutHint=_duskwireHint=_randomRodHint=_oppressorHint=_noiseformHint=_neverAfterHint=_fallenDivinityHint=_halibutHint=_fairylightHint=_natesBladeHint=_pinionsAriaHint=false;_wishkeeperMarker=null;_pointedViewport=viewport;}
        var region=_pointedCaptureHint is Rect hint?(ordinary|hint)&new Rect(0,0,viewport.Width,viewport.Height):ordinary;
        if(_fallenDivinityHint)region.Height=Math.Max(region.Height,Math.Min(viewport.Height,(int)(_fallenDivinityHeight*FallenDivinityReelDetector.Bottom))-region.Y);
        return _duskwireHint ? new Rect(region.X,region.Y,region.Width,viewport.Height-region.Y) : region;
    }

    public DetectionResult? TryAcquirePointedLayout(Mat pixels,int x=0,int y=0,bool debug=false)
    {
        long start=System.Diagnostics.Stopwatch.GetTimestamp();
        var result=ReadPointed(pixels,x,y,debug);
        if(result is not null){_webweaverHint=true;result.DetectionLatencyMs=result.FamilyProbeLatencyMs=System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;}
        return result;
    }

    // How far the rail may sit from its usual height, as a share of the window.
    // 3440x1369 and 1920x1009 agree within .002; a 2254x1353 capture is .007 lower.
    private static readonly double[] ReelShifts = [0, .007, -.007];
    private double _reelShift;
    private bool _reelShiftMeasured;
    private int _nextReelShift;
    private Size _reelWindow;
    private (Mat Pixels, double Height)? _bannerContext;

    public ReelLayout GetReelLayout(Size window)
    {
        if (_reelWindow != window) { _reelWindow = window; _reelShift = 0; _reelShiftMeasured = false; }
        return new ReelLayout(window.Width, window.Height, _reelShift);
    }

    /// <summary>Window region to capture while waiting for, fighting or finishing a reel.</summary>
    public Rect GetReelCapture(ReelLayout layout) => layout.IsReference
        ? GetReelCaptureRegion(layout.CaptureRegion, new Size(layout.Width, layout.Height))
        : (layout.CaptureRegion | GetReelBounds(layout)) & new Rect(0, 0, layout.Width, layout.Height);

    private Rect GetReelBounds(ReelLayout layout)
    {
        // Capture hints are kept in detector coordinates.
        var region = layout.ReelRegion;
        region.Y = layout.ToReelY(region.Y);
        region = GetReelCaptureRegion(region, new Size(layout.Width, layout.ToReelY(layout.Height)));
        region.Y = layout.ToWindowY(region.Y);
        return region;
    }

    /// <summary>
    /// The reel's part of a window capture, with the vertical offset and viewport
    /// height that every reel detector should be given for it.
    /// </summary>
    public (Mat Pixels, int X, int OffsetY, double Height) GetReelView(Mat capture, int x, int y, ReelLayout layout)
    {
        if (layout.IsReference) return (new Mat(capture, new Rect(0, 0, capture.Width, capture.Height)), x, y, layout.Height);
        var region = GetReelBounds(layout) & new Rect(x, y, capture.Width, capture.Height);
        return (new Mat(capture, new Rect(region.X - x, region.Y - y, region.Width, region.Height)),
            region.X, layout.ToReelY(region.Y), layout.ReelHeight);
    }

    /// <summary>
    /// Reads the reel from a window capture of any shape. While acquiring, a reel
    /// that is not at the usual height is also looked for slightly above and below.
    /// </summary>
    public DetectionResult ProcessReel(Mat capture, int x, int y, Size window, MinigameTheme theme, bool generateDebug, bool acquiring = false)
    {
        var layout = GetReelLayout(window);
        if (layout.IsReference || capture is null || capture.Empty())
            return ProcessTrack(capture!, x, y, window.Height / 1080.0, theme, generateDebug);
        var result = ReadReel(capture, x, y, layout, theme, generateDebug);
        if (!acquiring || result.HasLiveReel && _reelShiftMeasured) return result;
        if (!result.HasLiveReel)
        {
            // One other height per frame keeps the idle cost bounded.
            var others = ReelShifts.Where(s => s != _reelShift).ToArray();
            double candidate = others[_nextReelShift++ % others.Length];
            if (ScoreReel(capture, x, y, new ReelLayout(window.Width, window.Height, candidate), theme) == 0) return result;
        }
        // A misplaced layout can read part of a reel. Keep the height that reads the most.
        double best = ReelShifts.OrderBy(s => s == _reelShift ? 0 : 1)
            .MaxBy(s => ScoreReel(capture, x, y, new ReelLayout(window.Width, window.Height, s), theme));
        best = RefineReelShift(capture, x, y, window, best);
        _reelShiftMeasured = true;
        if (best == _reelShift) return result;
        result.Dispose();
        ResetReelTheme();
        _reelShift = best;
        return ReadReel(capture, x, y, GetReelLayout(window), theme, generateDebug);
    }

    // The white progress fill, when it can be seen, gives the exact height.
    private static double RefineReelShift(Mat capture, int x, int y, Size window, double shift)
    {
        var layout = new ReelLayout(window.Width, window.Height, shift);
        var view = new VisionProcessor().GetReelView(capture, x, y, layout);
        using var pixels = view.Pixels;
        if (FindReelProgress(pixels, view.OffsetY, view.Height, false, true) is not Rect fill) return shift;
        int stripTop = Math.Max(0, (int)(view.Height * .90) - view.OffsetY);
        double center = view.OffsetY + stripTop + fill.Y + fill.Height / 2.0;
        double refined = shift + (center - view.Height * .928) / window.Height;
        return Math.Abs(refined) <= .014 ? refined : shift;
    }

    private DetectionResult ReadReel(Mat capture, int x, int y, ReelLayout layout, MinigameTheme theme, bool generateDebug)
    {
        var view = GetReelView(capture, x, y, layout);
        using var pixels = view.Pixels;
        // Banner text follows the window height, not the reel's size.
        _bannerContext = (capture, layout.Height);
        try { return ProcessTrack(pixels, view.X, view.OffsetY, view.Height / 1080.0, theme, generateDebug); }
        finally { _bannerContext = null; }
    }

    private static int ScoreReel(Mat capture, int x, int y, ReelLayout layout, MinigameTheme theme)
    {
        // A separate reader: hints from one height must not steer another.
        var reader = new VisionProcessor();
        using var reading = reader.ReadReel(capture, x, y, layout, theme, false);
        if (!reading.HasLiveReel) return 0;
        var view = reader.GetReelView(capture, x, y, layout);
        using var pixels = view.Pixels;
        return 1 + (reading.BarFound ? 1 : 0) + (reading.ReelProgressFound ? 1 : 0) +
            (MeasureReelProgressFill(pixels, view.OffsetY, view.Height, reading.ResolvedTheme).HasValue ? 1 : 0);
    }

    // Full context is used only at entry, recovery and existing scene checks.
    // The active reel continues to use its directly captured measured region.
    public DetectionResult ProcessReelContext(Mat frame,MinigameTheme theme)
    {
        var layout=GetReelLayout(frame.Size());
        if(!layout.IsReference)
        {
            // Duskwire's shifted entry animation can end below the usual reel band.
            var bounds=layout.CaptureRegion;bounds.Height=frame.Height-bounds.Y;
            using var capture=new Mat(frame,bounds);
            var reading=ProcessReel(capture,bounds.X,bounds.Y,frame.Size(),theme,false,true);
            if(!reading.HasLiveReel&&theme is MinigameTheme.Default or MinigameTheme.AutoCalibrate)
            {
                var pointed=TryAcquirePointedLayout(frame,0,GetReelLayout(frame.Size()).ToReelY(0));
                if(pointed is not null){reading.Dispose();return pointed;}
            }
            return reading;
        }
        int half=Math.Min(frame.Width/2,(int)(frame.Height*.55));
        int left=frame.Width/2-half,top=(int)(frame.Height*.74),bottom=(int)(frame.Height*.94);
        var region=GetReelCaptureRegion(new Rect(left,top,half*2,bottom-top),frame.Size());
        using var duskwireCrop=new Mat(frame,new Rect(left,top,half*2,frame.Height-top));
        if(ReadDuskwire(duskwireCrop,left,top,frame.Height,theme,false,true) is {} duskwire)return duskwire;
        using var roi=new Mat(frame,region);
        var result=ProcessTrack(roi,region.X,region.Y,frame.Height/1080.0,theme,false);
        if(!result.HasLiveReel&&theme is MinigameTheme.Default or MinigameTheme.AutoCalibrate)
        {
            var special=TryAcquirePointedLayout(frame);
            if(special is not null){result.Dispose();return special;}
        }
        return result;
    }

    private DetectionResult? ReadPointed(Mat crop,int absOffsetX,int absOffsetY,bool generateDebug)
    {
        Rect? local=_pointedMeterHint is Rect hint?new Rect(hint.X-absOffsetX,hint.Y-absOffsetY,hint.Width,hint.Height):null;
        if(crop is null||crop.Empty()||PointedControlDetector.Find(crop,meterHint:local) is not PointedControlDetector.Observation current)return null;
        if(!current.MeterObserved){_pointedMeterHint=null;return new DetectionResult{DetectorPath="PointedFlared"};}
        _pointedMeterHint=new Rect(absOffsetX+current.Meter.X,absOffsetY+current.Meter.Y,current.Meter.Width,current.Meter.Height);
        int margin=Math.Max(3,(int)Math.Ceiling(current.Meter.Width*.03));
        // A missing marker remains missing. Reserve its search extent above
        // the currently observed body so a shifted UI can reacquire both tips.
        int top=current.Needle?.Y??(current.Body is Rect observedBody
            ?observedBody.Y-(int)Math.Ceiling(current.Meter.Width*.06):current.Meter.Y);
        _pointedCaptureHint=new Rect(absOffsetX+current.Meter.X-current.Meter.Width/2,
            absOffsetY+top-margin,current.Meter.Width*2,
            current.Meter.Bottom-top+margin*2);
        return new DetectionResult { DetectorPath="PointedFlared",FishFound=current.Needle.HasValue,ReelProgressFound=true,
            FishX=current.Needle is Rect needle?absOffsetX+needle.X+needle.Width/2:0,
            BarFound=current.Body.HasValue,BarLeft=current.Body is Rect l?absOffsetX+l.Left:0,
            BarRight=current.Body is Rect r?absOffsetX+r.Right:0,BarWidth=current.Body?.Width??0,
            BarCenter=current.Body is Rect b?absOffsetX+b.X+b.Width/2.0:0,
            AnnotatedFrame=generateDebug?crop.Clone():null };
    }
    private MinigameTheme? _lockedTheme;
    private MinigameTheme? _candidateTheme;
    private int _themeMatches;
    public void ResetReelTheme() { _pointedCaptureHint=_pointedMeterHint=null;_webweaverHint=_ordinaryLayoutHint=_duskwireHint=_randomRodHint=_oppressorHint=_noiseformHint=_neverAfterHint=_fallenDivinityHint=_halibutHint=_fairylightHint=_natesBladeHint=_pinionsAriaHint=false; _wishkeeperMarker=null; _lockedTheme = _candidateTheme = null; _themeMatches = 0; _doomBar = new(); }
    private static void MaskBar(Mat hsv, Mat output, MinigameTheme theme)
    {
        switch (theme)
        {
            case MinigameTheme.Feline:
                Cv2.InRange(hsv, new Scalar(135, 30, 200), new Scalar(179, 255, 255), output); break;
            case MinigameTheme.Trident:
                Cv2.InRange(hsv, new Scalar(35, 100, 200), new Scalar(90, 255, 255), output); break;
            case MinigameTheme.Golden:
                Cv2.InRange(hsv, new Scalar(18, 100, 200), new Scalar(35, 255, 255), output); break;
            case MinigameTheme.Ruinous:
                using (var mRed1 = new Mat())
                using (var mRed2 = new Mat())
                using (var mGreen = new Mat())
                {
                    // Red & Brown / Dim Red: Hue 0..35 and 155..179
                    Cv2.InRange(hsv, new Scalar(0, 25, 40), new Scalar(35, 255, 255), mRed1);
                    Cv2.InRange(hsv, new Scalar(155, 25, 40), new Scalar(179, 255, 255), mRed2);
                    Cv2.BitwiseOr(mRed1, mRed2, output);

                    // Olive / Green (unaligned drifting bar): Hue 35..90
                    Cv2.InRange(hsv, new Scalar(35, 20, 40), new Scalar(90, 255, 255), mGreen);
                    Cv2.BitwiseOr(output, mGreen, output);
                }
                break;
            case MinigameTheme.Doomsekkar:
                using (var m1 = new Mat())
                using (var m2 = new Mat())
                {
                    Cv2.InRange(hsv, new Scalar(120, 30, 110), new Scalar(165, 255, 255), m1);
                    Cv2.InRange(hsv, new Scalar(35, 40, 90), new Scalar(85, 255, 255), m2);
                    Cv2.BitwiseOr(m1, m2, output);
                }
                break;
            default:
                Cv2.InRange(hsv, new Scalar(0, 0, 201), new Scalar(179, 55, 255), output); break;
        }
    }
    private DetectionResult? ReadDuskwire(Mat crop,int x,int y,double height,MinigameTheme theme,bool debug,bool acquireShifted=false)
    {
        long started=System.Diagnostics.Stopwatch.GetTimestamp();
        if(theme is MinigameTheme.AutoCalibrate or MinigameTheme.Default or MinigameTheme.Duskwire
            && DuskwireReelDetector.Find(crop,y,height,acquireShifted||_duskwireHint||y+crop.Height<height*.96) is {} duskwire)
        {
            int shift=(int)Math.Round(y+duskwire.Needle.Y+duskwire.Needle.Height/2.0-height*.851);
            // The black fill can have no paired bright edges against dark water.
            // Its opaque rectangle at the measured meter origin is independent
            // current-frame evidence, including vertically animated reel UI.
            bool meter=DetectStructuralReelMeter(crop,y-shift,height) ||
                MeasureBlackReelFill(crop,y-shift,height,50) is not null;
            // During entry/layout animation the original short capture can end
            // above the meter. The independently measured opaque body and capsule
            // are still current evidence; expand the next capture instead of
            // discarding them and falling back to unrelated scenery. A missing
            // meter inside a complete context remains a failed observation.
            if(!meter && y+crop.Height>=height*.94+shift)return null;
            _duskwireHint=true;
            _randomRodHint=false;
            return new DetectionResult {DetectorPath="Duskwire",ResolvedTheme=MinigameTheme.Duskwire,
                BarFound=true,FishFound=true,ReelProgressFound=meter,
                BarLeft=x+duskwire.Body.Left,BarRight=x+duskwire.Body.Right,
                BarWidth=duskwire.Body.Width,BarCenter=x+duskwire.Body.X+duskwire.Body.Width/2.0,
                DetectionLatencyMs=System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                FishX=x+duskwire.Needle.X+duskwire.Needle.Width/2,AnnotatedFrame=debug?crop.Clone():null};
        }
        return null;
    }

    public DetectionResult ProcessTrack(Mat crop, int absOffsetX, int absOffsetY, double scaleFactor, MinigameTheme theme = MinigameTheme.Default, bool generateDebug = true)
    {
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        if(crop is null || crop.Empty())return new DetectionResult();
        if (theme is MinigameTheme.Hammyshork or MinigameTheme.AutoCalibrate or MinigameTheme.Default)
        {
            var shark = HammyshorkReelDetector.Find(crop, absOffsetY, scaleFactor * 1080);
            if (shark.HasValue || theme == MinigameTheme.Hammyshork)
            {
                var reading = new DetectionResult { DetectorPath = "Hammyshork", ResolvedTheme = MinigameTheme.Hammyshork };
                if (shark is { } observed)
                {
                    reading.FishFound = true;
                    if (observed.Body is Rect body)
                    {
                        reading.BarFound = true;
                        reading.BarLeft = absOffsetX + body.Left;
                        reading.BarRight = absOffsetX + body.Right;
                        reading.BarWidth = body.Width;
                        reading.BarCenter = reading.BarLeft + body.Width / 2.0;
                    }
                    reading.FishX = absOffsetX + observed.Marker.X + observed.Marker.Width / 2;
                    reading.ReelProgressFound = DetectReelProgress(crop, absOffsetY, scaleFactor * 1080);
                    if (generateDebug)
                    {
                        reading.AnnotatedFrame = crop.Clone();
                        if (observed.Body is Rect visibleBody)
                            Cv2.Rectangle(reading.AnnotatedFrame, visibleBody, Scalar.LimeGreen, 2);
                        Cv2.Rectangle(reading.AnnotatedFrame, observed.Marker, Scalar.Yellow, 2);
                    }
                }
                reading.DetectionLatencyMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                return reading;
            }
        }
        // Its marker resembles a fret to the Oppressor reader, so look for it first.
        if (theme is MinigameTheme.Fairylight or MinigameTheme.AutoCalibrate or MinigameTheme.Default
            && ReadFairylight(crop, absOffsetX, absOffsetY, scaleFactor * 1080, theme, generateDebug) is { } fairylight)
        {
            fairylight.DetectionLatencyMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            return fairylight;
        }
        if (theme is MinigameTheme.Oppressor or MinigameTheme.AutoCalibrate or MinigameTheme.Default
            && ReadOppressor(crop, absOffsetX, absOffsetY, scaleFactor * 1080, theme, generateDebug) is { } oppressor)
        {
            oppressor.DetectionLatencyMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            return oppressor;
        }
        if (theme is MinigameTheme.Noiseform or MinigameTheme.AutoCalibrate or MinigameTheme.Default
            && ReadNoiseform(crop, absOffsetX, absOffsetY, scaleFactor * 1080, theme, generateDebug) is { } noiseform)
        {
            noiseform.DetectionLatencyMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            return noiseform;
        }
        // Re-prove the acquired pointed layout before scanning other families.
        // A miss still probes Duskwire and ordinary rods on this same frame.
        double familyMs = 0;
        DetectionResult? ProbePointed()
        {
            long probe = System.Diagnostics.Stopwatch.GetTimestamp();
            var reading = ReadPointed(crop, absOffsetX, absOffsetY, generateDebug);
            familyMs += System.Diagnostics.Stopwatch.GetElapsedTime(probe).TotalMilliseconds;
            return reading;
        }

        bool automaticFamily = theme is MinigameTheme.AutoCalibrate or MinigameTheme.Default;
        bool probedPointed = _webweaverHint && automaticFamily;
        DetectionResult? result = null;
        if (probedPointed)
        {
            Rect? previousMeter = _pointedMeterHint;
            result = ProbePointed();
            if (result?.HasLiveReel == true)
            {
                _duskwireHint = _ordinaryLayoutHint = _randomRodHint = false;
                result.FamilyProbeLatencyMs = familyMs;
                result.DetectionLatencyMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                return result;
            }
            // A rejected hinted meter clears its location. A fresh, unhinted
            // search can then acquire a different meter on this same frame.
            if (previousMeter.HasValue && !_pointedMeterHint.HasValue)
            {
                result?.Dispose();
                result = null;
                probedPointed = false;
            }
        }
        if ((automaticFamily || theme == MinigameTheme.HalibutHarpoon)
            && ReadHalibut(crop, absOffsetX, absOffsetY, scaleFactor * 1080, theme, generateDebug) is { } halibut)
        {
            result?.Dispose();
            halibut.FamilyProbeLatencyMs = familyMs;
            halibut.DetectionLatencyMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            return halibut;
        }
        if ((automaticFamily || theme == MinigameTheme.FallenDivinity)
            && ReadFallenDivinity(crop, absOffsetX, absOffsetY, scaleFactor * 1080, theme, generateDebug) is { } divinity)
        {
            result?.Dispose();
            divinity.FamilyProbeLatencyMs = familyMs;
            divinity.DetectionLatencyMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            return divinity;
        }
        if ((automaticFamily || theme == MinigameTheme.Ruinous)
            && ReadNatesBlade(crop, absOffsetX, absOffsetY, scaleFactor * 1080, generateDebug) is { } blade)
        {
            result?.Dispose();
            blade.FamilyProbeLatencyMs = familyMs;
            blade.DetectionLatencyMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            return blade;
        }
        if ((automaticFamily || theme == MinigameTheme.PinionsAria)
            && ReadPinionsAria(crop, absOffsetX, absOffsetY, scaleFactor * 1080, theme, generateDebug) is { } aria)
        {
            result?.Dispose();
            aria.FamilyProbeLatencyMs = familyMs;
            aria.DetectionLatencyMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            return aria;
        }
        if (automaticFamily || theme is MinigameTheme.Fabulous or MinigameTheme.LemonadeSerenade)
        {
            double height = scaleFactor * 1080;
            if (ReadPainted(crop, absOffsetX, absOffsetY, height, theme, generateDebug) is { } reading)
            {
                result?.Dispose();
                reading.FamilyProbeLatencyMs = familyMs;
                reading.DetectionLatencyMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                return reading;
            }
        }
        if (automaticFamily || theme == MinigameTheme.RandomRod)
        {
            double height = scaleFactor * 1080;
            var observed = RandomRodReelDetector.Find(crop, absOffsetY, height);
            bool activeRandomRod = !observed.HasValue && automaticFamily && _randomRodHint
                && MeasureReelProgressFill(crop, absOffsetY, height, MinigameTheme.RandomRod).HasValue;
            if (!observed.HasValue && automaticFamily && _randomRodHint && !activeRandomRod)
                _randomRodHint = false;
            if (observed.HasValue || theme == MinigameTheme.RandomRod || activeRandomRod)
            {
                result?.Dispose();
                var reading = new DetectionResult { DetectorPath = "RandomRod", ResolvedTheme = MinigameTheme.RandomRod };
                if (observed is { } reel)
                {
                    _randomRodHint = true;
                    _webweaverHint = _duskwireHint = _ordinaryLayoutHint = false;
                    _pointedCaptureHint = _pointedMeterHint = null;
                    reading.BarFound = reading.FishFound = true;
                    reading.BarLeft = absOffsetX + reel.Body.Left;
                    reading.BarRight = absOffsetX + reel.Body.Right;
                    reading.BarWidth = reel.Body.Width;
                    reading.BarCenter = reading.BarLeft + reel.Body.Width / 2.0;
                    reading.FishX = absOffsetX + reel.Marker.X + reel.Marker.Width / 2;
                    reading.ReelProgressFound = MeasureReelProgressFill(crop, absOffsetY, height, MinigameTheme.RandomRod).HasValue;
                    if (generateDebug)
                    {
                        reading.AnnotatedFrame = crop.Clone();
                        Cv2.Rectangle(reading.AnnotatedFrame, reel.Body, Scalar.LimeGreen, 2);
                        Cv2.Rectangle(reading.AnnotatedFrame, reel.Marker, Scalar.Yellow, 2);
                    }
                }
                reading.FamilyProbeLatencyMs = familyMs;
                reading.DetectionLatencyMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                return reading;
            }
        }
        if (automaticFamily || theme == MinigameTheme.Wishkeeper)
        {
            double height = scaleFactor * 1080;
            // A gold burst or fire can hide the marker for a moment. The bar
            // stays visible, so keep reading it in the last marker's rows.
            Rect? hint = _wishkeeperMarker is Rect last && _wishkeeperMisses < WishkeeperHintFrames
                ? last with { X = last.X - absOffsetX, Y = last.Y - absOffsetY } : null;
            var observed = WishkeeperReelDetector.Find(crop, absOffsetY, height, hint);
            if (observed?.Marker is Rect seen)
            {
                _wishkeeperMarker = seen with { X = seen.X + absOffsetX, Y = seen.Y + absOffsetY };
                _wishkeeperMisses = 0;
            }
            else if (_wishkeeperMarker.HasValue && ++_wishkeeperMisses >= WishkeeperHintFrames)
                _wishkeeperMarker = null;
            if (observed.HasValue || theme == MinigameTheme.Wishkeeper)
            {
                result?.Dispose();
                var reading = new DetectionResult { DetectorPath = "Wishkeeper", ResolvedTheme = MinigameTheme.Wishkeeper };
                if (observed is { } reel)
                {
                    _webweaverHint = _duskwireHint = _ordinaryLayoutHint = false;
                    _pointedCaptureHint = _pointedMeterHint = null;
                    reading.BarFound = true;
                    reading.BarLeft = absOffsetX + reel.Body.Left;
                    reading.BarRight = absOffsetX + reel.Body.Right;
                    reading.BarWidth = reel.Body.Width;
                    reading.BarCenter = reading.BarLeft + reel.Body.Width / 2.0;
                    if (reel.Marker is Rect marker)
                    {
                        reading.FishFound = true;
                        reading.FishX = absOffsetX + marker.X + marker.Width / 2;
                    }
                    reading.ReelProgressFound = MeasureReelProgressFill(crop, absOffsetY, height).HasValue;
                    if (generateDebug)
                    {
                        reading.AnnotatedFrame = crop.Clone();
                        Cv2.Rectangle(reading.AnnotatedFrame, reel.Body, Scalar.LimeGreen, 2);
                        if (reel.Marker is Rect shown) Cv2.Rectangle(reading.AnnotatedFrame, shown, Scalar.Yellow, 2);
                    }
                }
                reading.FamilyProbeLatencyMs = familyMs;
                reading.DetectionLatencyMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                return reading;
            }
        }
        if (automaticFamily || theme is MinigameTheme.NeverAfter or MinigameTheme.Ruinous)
        {
            double height = scaleFactor * 1080;
            var fill = NeverAfterReelDetector.MeasureFill(crop, absOffsetY, height);
            var observed = fill.HasValue ? NeverAfterReelDetector.Find(crop, absOffsetY, height) : null;
            // Only a bar and fish together start this reel. After that, its meter
            // shows that it goes on while an effect hides one of them.
            bool active = observed is { Marker: not null } || _neverAfterHint && fill.HasValue;
            if (!active) _neverAfterHint = false;
            if (active || theme == MinigameTheme.NeverAfter)
            {
                result?.Dispose();
                var reading = new DetectionResult { DetectorPath = "NeverAfter", ResolvedTheme = MinigameTheme.NeverAfter };
                if (active)
                {
                    _neverAfterHint = true;
                    _webweaverHint = _duskwireHint = _ordinaryLayoutHint = _randomRodHint = false;
                    _pointedCaptureHint = _pointedMeterHint = null;
                    reading.ReelProgressFound = true;
                    if (generateDebug) reading.AnnotatedFrame = crop.Clone();
                    if (observed is { } reel)
                    {
                        reading.BarFound = true;
                        reading.BarLeft = absOffsetX + reel.Body.Left;
                        reading.BarRight = absOffsetX + reel.Body.Right;
                        reading.BarWidth = reel.Body.Width;
                        reading.BarCenter = reading.BarLeft + reel.Body.Width / 2.0;
                        if (reading.AnnotatedFrame is { } frame) Cv2.Rectangle(frame, reel.Body, Scalar.LimeGreen, 2);
                        if (reel.Marker is Rect fish)
                        {
                            reading.FishFound = true;
                            reading.FishX = absOffsetX + fish.X + fish.Width / 2;
                            if (reading.AnnotatedFrame is { } shown) Cv2.Rectangle(shown, fish, Scalar.Yellow, 2);
                        }
                    }
                }
                reading.FamilyProbeLatencyMs = familyMs;
                reading.DetectionLatencyMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                return reading;
            }
        }
        var duskwire=ReadDuskwire(crop,absOffsetX,absOffsetY,scaleFactor*1080,theme,generateDebug);
        if(duskwire is not null || theme==MinigameTheme.Duskwire)
        {
            result?.Dispose();
            var reading=duskwire??new DetectionResult {DetectorPath="Duskwire",ResolvedTheme=MinigameTheme.Duskwire};
            reading.DetectionLatencyMs=System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            return reading;
        }
        // A hint changes search order only; every component is re-proved now.
        if (_webweaverHint && !probedPointed)
        {
            result = ProbePointed();
            probedPointed = true;
        }
        if(result is null)
        {
            _webweaverHint=false;
            _pointedCaptureHint=_pointedMeterHint=null;
            result=ProcessTrackLegacy(crop,absOffsetX,absOffsetY,scaleFactor,theme,generateDebug);
            bool ordinaryBarOnly=_ordinaryLayoutHint&&result.BarFound&&result.ReelProgressFound;
            if (!result.HasLiveReel && !ordinaryBarOnly && !probedPointed && automaticFamily)
            {
                var special=ProbePointed();if(special is not null){result.Dispose();result=special;}
            }
        }
        _webweaverHint=result.DetectorPath=="PointedFlared";
        if(_duskwireHint && !result.BarFound)result.FishFound=false;
        if(result.BarFound && result.FishFound){_duskwireHint=false;_randomRodHint=false;}
        _ordinaryLayoutHint=!_webweaverHint&&result.BarFound&&result.ReelProgressFound
            &&(_ordinaryLayoutHint||result.FishFound);
        result.FamilyProbeLatencyMs=familyMs;
        result.DetectionLatencyMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        return result;
    }

    /// <summary>
    /// Reads the Fabulous Rod and Lemonade Serenade. Null when neither is shown,
    /// unless one of them is the selected theme.
    /// </summary>
    private DetectionResult? ReadPainted(Mat crop, int x, int y, double height, MinigameTheme theme, bool debug)
    {
        Rect body, marker;
        MinigameTheme rod;
        if (theme != MinigameTheme.LemonadeSerenade && FabulousReelDetector.Find(crop, y, height) is { } fabulous)
            (body, marker, rod) = (fabulous.Body, fabulous.Marker, MinigameTheme.Fabulous);
        else if (theme != MinigameTheme.Fabulous && LemonadeSerenadeReelDetector.Find(crop, y, height) is { } lemonade)
            (body, marker, rod) = (lemonade.Body, lemonade.Marker, MinigameTheme.LemonadeSerenade);
        else return theme is MinigameTheme.Fabulous or MinigameTheme.LemonadeSerenade
            ? new DetectionResult { DetectorPath = theme.ToString(), ResolvedTheme = theme } : null;

        _webweaverHint = _duskwireHint = _ordinaryLayoutHint = _randomRodHint = false;
        _pointedCaptureHint = _pointedMeterHint = null;
        var reading = new DetectionResult { DetectorPath = rod.ToString(), ResolvedTheme = rod,
            BarFound = true, BarLeft = x + body.Left, BarRight = x + body.Right, BarWidth = body.Width,
            BarCenter = x + body.Left + body.Width / 2.0,
            FishFound = true, FishX = x + marker.X + marker.Width / 2,
            ReelProgressFound = MeasureReelProgressFill(crop, y, height, rod).HasValue };
        if (debug)
        {
            reading.AnnotatedFrame = crop.Clone();
            Cv2.Rectangle(reading.AnnotatedFrame, body, Scalar.LimeGreen, 2);
            Cv2.Rectangle(reading.AnnotatedFrame, marker, Scalar.Yellow, 2);
        }
        return reading;
    }

    private DetectionResult? ReadHalibut(Mat crop, int x, int y, double height, MinigameTheme theme, bool debug)
    {
        bool selected = theme == MinigameTheme.HalibutHarpoon;
        var observed = HalibutReelDetector.Find(crop, y, height);
        // Bar and harpoon together identify the rod. After that the bar alone
        // shows that the reel goes on while an effect hides the harpoon.
        if (observed is not { } reel || reel.Marker is null && !_halibutHint && !selected)
        {
            if (_halibutHint && ++_halibutMissed > HalibutMissesAllowed) _halibutHint = false;
            if (!_halibutHint && !selected) return null;
            return new DetectionResult { DetectorPath = "HalibutHarpoon", ResolvedTheme = MinigameTheme.HalibutHarpoon,
                ReelProgressFound = HalibutReelDetector.MeasureFill(crop, y, height).HasValue };
        }
        _halibutHint = true;
        _halibutMissed = 0;
        _webweaverHint = _duskwireHint = _ordinaryLayoutHint = _randomRodHint = false;
        _pointedCaptureHint = _pointedMeterHint = null;
        var reading = new DetectionResult { DetectorPath = "HalibutHarpoon", ResolvedTheme = MinigameTheme.HalibutHarpoon,
            BarFound = true, BarLeft = x + reel.Body.Left, BarRight = x + reel.Body.Right, BarWidth = reel.Body.Width,
            BarCenter = x + reel.Body.Left + reel.Body.Width / 2.0,
            ReelProgressFound = HalibutReelDetector.MeasureFill(crop, y, height).HasValue,
            // The reel is still up, so there is no catch to look for yet. That search is slow.
            CatchNotificationFound = false };
        if (reel.Marker is Rect harpoon)
        {
            reading.FishFound = true;
            reading.FishX = x + harpoon.X + harpoon.Width / 2;
        }
        if (reel.Mark is Rect mark) reading.RailMark = (x + mark.Left, x + mark.Right);
        if (debug)
        {
            reading.AnnotatedFrame = crop.Clone();
            Cv2.Rectangle(reading.AnnotatedFrame, reel.Body, Scalar.LimeGreen, 2);
            if (reel.Marker is Rect seen) Cv2.Rectangle(reading.AnnotatedFrame, seen, Scalar.Yellow, 2);
            if (reel.Mark is Rect shown) Cv2.Rectangle(reading.AnnotatedFrame, shown, Scalar.Yellow, 2);
        }
        return reading;
    }

    private DetectionResult? ReadFairylight(Mat crop, int x, int y, double height, MinigameTheme theme, bool debug)
    {
        bool selected = theme == MinigameTheme.Fairylight;
        var observed = FairylightReelDetector.Find(crop, y, height, _fairylightHint);
        // Bar, marker and bulbs together identify the rod. After that the bar alone
        // shows that the reel goes on while an effect hides the others.
        if (observed is not { } reel || !_fairylightHint && (reel.Marker is null && !selected || !FairylightReelDetector.HasLights(crop, y, height)))
        {
            if (_fairylightHint && ++_fairylightMissed > FairylightMissesAllowed) _fairylightHint = false;
            return selected ? new DetectionResult { DetectorPath = "Fairylight", ResolvedTheme = MinigameTheme.Fairylight } : null;
        }
        _fairylightHint = true;
        _fairylightMissed = 0;
        return Reading("Fairylight", MinigameTheme.Fairylight, crop, x, reel.Body, reel.Marker,
            FairylightReelDetector.MeasureFill(crop, y, height).HasValue, debug);
    }

    private DetectionResult? ReadNatesBlade(Mat crop, int x, int y, double height, bool debug)
    {
        // The whole reel is needed once. After that fire may hide the meter or the fish.
        if (NatesBladeReelDetector.Find(crop, y, height) is not { } reel
            || !_natesBladeHint && (reel.Marker is null || !reel.Meter))
        {
            if (_natesBladeHint && ++_natesBladeMissed > NatesBladeMissesAllowed) _natesBladeHint = false;
            return null;
        }
        _natesBladeHint = true;
        _natesBladeMissed = 0;
        return Reading("NatesBlade", MinigameTheme.Ruinous, crop, x, reel.Body, reel.Marker, reel.Meter, debug);
    }

    private DetectionResult Reading(string path, MinigameTheme rod, Mat crop, int x, Rect body, Rect? marker, bool progress, bool debug)
    {
        _webweaverHint = _duskwireHint = _ordinaryLayoutHint = _randomRodHint = false;
        _pointedCaptureHint = _pointedMeterHint = null;
        var reading = new DetectionResult { DetectorPath = path, ResolvedTheme = rod,
            BarFound = true, BarLeft = x + body.Left, BarRight = x + body.Right, BarWidth = body.Width,
            BarCenter = x + body.Left + body.Width / 2.0, ReelProgressFound = progress };
        if (marker is Rect fish)
        {
            reading.FishFound = true;
            reading.FishX = x + fish.X + fish.Width / 2;
        }
        if (debug)
        {
            reading.AnnotatedFrame = crop.Clone();
            Cv2.Rectangle(reading.AnnotatedFrame, body, Scalar.LimeGreen, 2);
            if (marker is Rect seen) Cv2.Rectangle(reading.AnnotatedFrame, seen, Scalar.Yellow, 2);
        }
        return reading;
    }

    private DetectionResult? ReadFallenDivinity(Mat crop, int x, int y, double height, MinigameTheme theme, bool debug)
    {
        bool selected = theme == MinigameTheme.FallenDivinity;
        var reading = new DetectionResult { DetectorPath = "FallenDivinity", ResolvedTheme = MinigameTheme.FallenDivinity };
        // Bar and sword together identify the rod. After that the bar alone
        // shows that the reel goes on while an effect hides the sword.
        if (FallenDivinityReelDetector.Find(crop, y, height) is not { } reel || reel.Marker is null && !_fallenDivinityHint && !selected)
        {
            if (_fallenDivinityHint && ++_fallenDivinityMissed > FallenDivinityMissesAllowed) _fallenDivinityHint = false;
            if (_fallenDivinityHint || selected) return reading;
            reading.Dispose();
            return null;
        }
        _fallenDivinityHint = true;
        _fallenDivinityMissed = 0;
        _fallenDivinityHeight = height;
        _webweaverHint = _duskwireHint = _ordinaryLayoutHint = _randomRodHint = false;
        _pointedCaptureHint = _pointedMeterHint = null;
        reading.BarFound = true;
        reading.BarLeft = x + reel.Body.Left;
        reading.BarRight = x + reel.Body.Right;
        reading.BarWidth = reel.Body.Width;
        reading.BarCenter = reading.BarLeft + reel.Body.Width / 2.0;
        if (reel.Marker is Rect sword)
        {
            reading.FishFound = true;
            reading.FishX = x + sword.X + sword.Width / 2;
        }
        reading.ReelProgressFound = FallenDivinityReelDetector.MeasureFill(crop, y, height).HasValue;
        if (debug)
        {
            reading.AnnotatedFrame = crop.Clone();
            Cv2.Rectangle(reading.AnnotatedFrame, reel.Body, Scalar.LimeGreen, 2);
            if (reel.Marker is Rect seen) Cv2.Rectangle(reading.AnnotatedFrame, seen, Scalar.Yellow, 2);
        }
        return reading;
    }

    private DetectionResult? ReadPinionsAria(Mat crop, int x, int y, double height, MinigameTheme theme, bool debug)
    {
        bool selected = theme == MinigameTheme.PinionsAria;
        var reading = new DetectionResult { DetectorPath = "PinionsAria", ResolvedTheme = MinigameTheme.PinionsAria };
        // Bar and stem together identify the rod. After that the bar alone
        // shows that the reel goes on while an effect hides the stem.
        if (PinionsAriaReelDetector.Find(crop, y, height, _pinionsAriaHint ? _pinionsAriaAxis - y : null) is not { } reel || reel.Marker is null && !_pinionsAriaHint && !selected)
        {
            if (_pinionsAriaHint && ++_pinionsAriaMissed > PinionsAriaMissesAllowed) _pinionsAriaHint = false;
            if (_pinionsAriaHint || selected) return reading;
            reading.Dispose();
            return null;
        }
        if (!_pinionsAriaHint) _pinionsAriaAxis = y + reel.Body.Y + reel.Body.Height / 2.0;
        _pinionsAriaHint = true;
        _pinionsAriaMissed = 0;
        _webweaverHint = _duskwireHint = _ordinaryLayoutHint = _randomRodHint = false;
        _pointedCaptureHint = _pointedMeterHint = null;
        reading.BarFound = true;
        reading.BarLeft = x + reel.Body.Left;
        reading.BarRight = x + reel.Body.Right;
        reading.BarWidth = reel.Body.Width;
        reading.BarCenter = reading.BarLeft + reel.Body.Width / 2.0;
        if (reel.Marker is Rect stem)
        {
            _pinionsAriaAxis = y + stem.Y + stem.Height / 2.0;
            reading.FishFound = true;
            reading.FishX = x + stem.X + stem.Width / 2;
        }
        reading.ReelProgressFound = PinionsAriaReelDetector.MeasureFill(crop, y, height).HasValue;
        // The reel is still up, so there is no catch to look for yet. That search is slow.
        reading.CatchNotificationFound = false;
        if (debug)
        {
            reading.AnnotatedFrame = crop.Clone();
            Cv2.Rectangle(reading.AnnotatedFrame, reel.Body, Scalar.LimeGreen, 2);
            if (reel.Marker is Rect seen) Cv2.Rectangle(reading.AnnotatedFrame, seen, Scalar.Yellow, 2);
        }
        return reading;
    }

    private DetectionResult? ReadOppressor(Mat crop, int x, int y, double height, MinigameTheme theme, bool debug)
    {
        bool selected = theme == MinigameTheme.Oppressor;
        if (!_oppressorHint) _oppressorWidth = _oppressorMissed = 0;
        var spot = OppressorParryDetector.Find(crop, x, y, height);
        // A new reel can start with the bar already off the fish and drawn dark. That
        // is enough for a rod this session has already identified.
        bool known = _oppressorHint || selected || _oppressorSeen &&
            OppressorReelDetector.ShowsNeck(crop, y, height) && OppressorReelDetector.ShowsFrame(crop, y, height);
        var observed = OppressorReelDetector.Find(crop, y, height, known, _oppressorWidth,
            spot is { } at ? (at.Left - x, at.Right - x) : null, out bool wholeBar, out bool shaken);
        double? fill = OppressorReelDetector.MeasureFill(crop, y, height);
        // Bar and blade together identify the rod. After that, the bar, the
        // fretboard or the stun keeps the frets away from the other readers.
        bool acquired = observed is { Blade: not null };
        // The gear behind the bar of Nate's Blade passes for a neck. Its whole reel shows that the rod was changed.
        if (!acquired && !selected && (_oppressorHint || _oppressorSeen) && NatesBladeReelDetector.Find(crop, y, height) is { Marker: not null, Meter: true })
        {
            _oppressorHint = false;
            return null;
        }
        bool stunned = !acquired && (_oppressorHint || selected) && OppressorReelDetector.IsStunned(crop, y, height);
        bool neck = observed.HasValue || stunned || shaken || (_oppressorHint || selected) && OppressorReelDetector.ShowsNeck(crop, y, height);
        bool continuing = (_oppressorHint || selected) && neck;
        if (!acquired && !continuing)
        {
            if (_oppressorHint && ++_oppressorMissed <= OppressorMissesAllowed)
                return new DetectionResult { DetectorPath = "Oppressor", ResolvedTheme = MinigameTheme.Oppressor,
                    Parry = spot };
            _oppressorHint = false;
            return selected ? new DetectionResult { DetectorPath = "Oppressor", ResolvedTheme = MinigameTheme.Oppressor } : null;
        }
        _oppressorHint = _oppressorSeen = true;
        _oppressorMissed = 0;
        if (wholeBar && observed is { } full) _oppressorWidth = full.Body.Width;
        _webweaverHint = _duskwireHint = _ordinaryLayoutHint = _randomRodHint = false;
        _pointedCaptureHint = _pointedMeterHint = null;
        var reading = new DetectionResult { DetectorPath = "Oppressor", ResolvedTheme = MinigameTheme.Oppressor,
            ReelProgressFound = fill.HasValue && neck, ControlStunned = stunned,
            Parry = stunned ? null : spot, ReelStillUp = shaken || neck && OppressorReelDetector.ShowsFrame(crop, y, height), AnnotatedFrame = debug ? crop.Clone() : null };
        // The reel is still up, so there is no catch to look for yet. That search
        // takes about ten times longer than a frame and outlasts the parry window.
        if (observed.HasValue || stunned) reading.CatchNotificationFound = false;
        if (observed is not { } reel) return reading;
        reading.BarFound = true;
        reading.BarAltered = reel.Altered;
        reading.BarLeft = x + reel.Body.Left;
        reading.BarRight = x + reel.Body.Right;
        reading.BarWidth = reel.Body.Width;
        reading.BarCenter = reading.BarLeft + reel.Body.Width / 2.0;
        if (reel.Blade is Rect blade)
        {
            reading.FishFound = true;
            reading.FishX = x + blade.X + blade.Width / 2;
        }
        if (reading.AnnotatedFrame is { } frame)
        {
            Cv2.Rectangle(frame, reel.Body, Scalar.LimeGreen, 2);
            if (reel.Blade is Rect marker) Cv2.Rectangle(frame, marker, Scalar.Yellow, 2);
        }
        return reading;
    }

    private DetectionResult? ReadNoiseform(Mat crop, int x, int y, double height, MinigameTheme theme, bool debug)
    {
        bool selected = theme == MinigameTheme.Noiseform;
        if (!_noiseformHint) _noiseformWidth = _noiseformBarless = 0;
        var observed = NoiseformReelDetector.Find(crop, y, height, _noiseformWidth);
        bool acquired = observed is { BothArrows: true, Marker: not null };
        _noiseformBarless = observed is { Body: not null } ? 0 : _noiseformBarless + 1;
        if (_noiseformBarless > NoiseformBarlessAllowed) _noiseformHint = false;
        double? fill = acquired || _noiseformHint || selected ? NoiseformReelDetector.MeasureFill(crop, y, height) : null;
        // Arrows, marker and meter together identify the rod. After that, any of
        // them keeps its green decoration away from the other readers.
        if (!(acquired && fill.HasValue) && !((_noiseformHint || selected) && (observed.HasValue || fill.HasValue)))
        {
            _noiseformHint = false;
            return selected ? new DetectionResult { DetectorPath = "Noiseform", ResolvedTheme = MinigameTheme.Noiseform } : null;
        }
        _noiseformHint = true;
        _webweaverHint = _duskwireHint = _ordinaryLayoutHint = _randomRodHint = false;
        _pointedCaptureHint = _pointedMeterHint = null;
        var reading = new DetectionResult { DetectorPath = "Noiseform", ResolvedTheme = MinigameTheme.Noiseform,
            ReelProgressFound = fill.HasValue, AnnotatedFrame = debug ? crop.Clone() : null };
        if (observed is not { } reel) return reading;
        reading.Zones = reel.Zones.Select(z => new NoiseformZone(z.Shape, x + z.Left, x + z.Right)).ToArray();
        if (reel.Body is Rect body)
        {
            if (reel.BothArrows) _noiseformWidth = body.Width;
            reading.BarFound = true;
            reading.BarLeft = x + body.Left;
            reading.BarRight = x + body.Right;
            reading.BarWidth = body.Width;
            reading.BarCenter = reading.BarLeft + body.Width / 2.0;
        }
        if (reel.Marker is Rect marker)
        {
            reading.FishFound = true;
            reading.FishX = x + marker.X + marker.Width / 2;
        }
        if (reading.AnnotatedFrame is { } frame)
        {
            if (reel.Body is Rect shownBody) Cv2.Rectangle(frame, shownBody, Scalar.LimeGreen, 2);
            if (reel.Marker is Rect shownMarker) Cv2.Rectangle(frame, shownMarker, Scalar.Yellow, 2);
        }
        return reading;
    }

    private DetectionResult ProcessTrackLegacy(Mat crop, int absOffsetX, int absOffsetY, double scaleFactor, MinigameTheme theme, bool generateDebug)
    {
        if (crop == null || crop.Empty()) return new DetectionResult();
        double viewportHeight = scaleFactor * 1080;
        // Keep the established bar/needle search unchanged. The extra strip is
        // solely for independent evidence that a dim/translucent reel is active.
        int trackHeight = Math.Clamp((int)(viewportHeight * .91) - absOffsetY, 1, crop.Height);
        using var track = new Mat(crop, new Rect(0, 0, crop.Width, trackHeight));
        // Glorp uses a green outlined needle and progress meter, with a bar
        // that switches between lime and translucent brown during the reel.
        if (theme == MinigameTheme.Glorp || theme == MinigameTheme.AutoCalibrate)
        {
            var glorp = ProcessGlorp(crop, absOffsetX, absOffsetY, viewportHeight, generateDebug);
            if (glorp.HasLiveReel)
            {
                if (theme == MinigameTheme.AutoCalibrate)
                {
                    _themeMatches = _candidateTheme == MinigameTheme.Glorp ? _themeMatches + 1 : 1;
                    _candidateTheme = MinigameTheme.Glorp;
                    if (_themeMatches >= 2) _lockedTheme = MinigameTheme.Glorp;
                }
                return glorp;
            }
            if (theme == MinigameTheme.Glorp || _lockedTheme == MinigameTheme.Glorp) return glorp;
            glorp.Dispose();
        }
        if (theme == MinigameTheme.Doomsekkar || theme == MinigameTheme.AutoCalibrate)
        {
            var doom = ProcessDoomsekkar(crop, absOffsetX, absOffsetY, viewportHeight, generateDebug);
            if (doom.HasLiveReel && doom.BarFound)
            {
                if (theme == MinigameTheme.AutoCalibrate)
                {
                    _themeMatches = _candidateTheme == MinigameTheme.Doomsekkar ? _themeMatches + 1 : 1;
                    _candidateTheme = MinigameTheme.Doomsekkar;
                    if (_themeMatches >= 2) _lockedTheme = MinigameTheme.Doomsekkar;
                }
                return doom;
            }
            if (theme == MinigameTheme.Doomsekkar || _lockedTheme == MinigameTheme.Doomsekkar) return doom;
            doom.Dispose();
        }
        using var trackHsv = new Mat();
        var result = ProcessTrackCore(track, trackHsv, absOffsetX, absOffsetY, scaleFactor,
            theme == MinigameTheme.AutoCalibrate ? _lockedTheme ?? MinigameTheme.Default : theme, generateDebug);
        result.ReelProgressFound = DetectReelProgress(crop, absOffsetY, viewportHeight);
        bool ordinaryTheme = theme is MinigameTheme.AutoCalibrate or MinigameTheme.Default or MinigameTheme.Ruinous;
        Rect? glyph = ordinaryTheme || !result.HasLiveReel ? DetectInlineReelFish(crop, absOffsetY, viewportHeight) : null;
        bool? structuralMeter = null;
        bool HasStructuralMeter() => structuralMeter ??= DetectStructuralReelMeter(crop, absOffsetY, viewportHeight)
            || glyph.HasValue && DetectColoredReelMeter(crop, absOffsetY, viewportHeight);
        // Bright scenery can join the white progress fill into a non-rectangular
        // color component. A current fish marker plus the meter's paired edges
        // is independent evidence and allows geometric bar recovery below.
        if (!result.ReelProgressFound && result.FishFound
            && theme is MinigameTheme.AutoCalibrate or MinigameTheme.Default or MinigameTheme.Ruinous)
            result.ReelProgressFound = HasStructuralMeter();
        if (theme == MinigameTheme.AutoCalibrate && (!result.BarFound || !_lockedTheme.HasValue))
        {
            // Evaluate colors separately: a union mask would merge a white bar
            // into bright green scenery and destroy its rectangular boundary.
            foreach (var candidate in new[] { MinigameTheme.Feline, MinigameTheme.Trident, MinigameTheme.Golden })
            {
                var alternative = ProcessTrackCore(track, trackHsv, absOffsetX, absOffsetY, scaleFactor, candidate, generateDebug, requireBarAndFish: true);
                alternative.ReelProgressFound = result.ReelProgressFound;
                if (alternative.BarFound && alternative.FishFound)
                {
                    result.Dispose();
                    result = alternative;
                    _lockedTheme = candidate;
                    break;
                }
                alternative.Dispose();
            }
        }
        if ((theme == MinigameTheme.Ruinous || _lockedTheme == MinigameTheme.Ruinous) && !result.BarFound)
        {
            var whiteAlt = ProcessTrackCore(track, trackHsv, absOffsetX, absOffsetY, scaleFactor, MinigameTheme.Default, generateDebug, requireBarAndFish: true);
            whiteAlt.ReelProgressFound = result.ReelProgressFound;
            if (whiteAlt.BarFound && whiteAlt.FishFound)
            {
                result.Dispose();
                result = whiteAlt;
                result.ResolvedTheme = MinigameTheme.Ruinous;
            }
            else
            {
                whiteAlt.Dispose();
            }
        }
        bool verifyOutline = ordinaryTheme && (result.ResolvedTheme == MinigameTheme.Ruinous || !result.BarFound || !result.FishFound);
        Rect? solidBar = (verifyOutline || glyph.HasValue) && HasStructuralMeter()
            ? DetectSolidReelBar(track, absOffsetY, viewportHeight) : null;
        // The gold glyph, body and meter together identify Nate's layout even
        // when the generic needle search also finds a vertical line in scenery.
        if (glyph is Rect inlineFish && HasStructuralMeter()
            && (solidBar ?? DetectInlineReelBar(track, absOffsetY, viewportHeight)) is Rect inlineBar)
        {
            result.FishFound = result.BarFound = result.ReelProgressFound = true;
            result.FishX = absOffsetX + inlineFish.X + inlineFish.Width / 2;
            result.BarLeft = absOffsetX + inlineBar.Left;
            result.BarRight = absOffsetX + inlineBar.Right;
            result.BarWidth = inlineBar.Width;
            result.BarCenter = (result.BarLeft + result.BarRight) / 2.0;
            result.ResolvedTheme = MinigameTheme.Ruinous;
            // A current glyph, body and meter outweigh a color hint acquired
            // from a bright companion before the reel finished appearing.
            if (theme == MinigameTheme.AutoCalibrate) _lockedTheme = MinigameTheme.Ruinous;
        }
        else if (verifyOutline && HasStructuralMeter()
            && (solidBar ?? DetectGeometricReelBar(track, absOffsetY, viewportHeight)) is Rect outlinedBar)
        {
            var outlined = ProcessTrackCore(track, trackHsv, absOffsetX, absOffsetY, scaleFactor,
                MinigameTheme.Default, generateDebug, outlinedBar);
            if (outlined.FishFound)
            {
                result.Dispose();
                result = outlined;
                result.ReelProgressFound = true;
                result.ResolvedTheme = MinigameTheme.Ruinous;
            }
            else outlined.Dispose();
        }
        if (!result.HasLiveReel && HasStructuralMeter()
            && (solidBar ?? ((theme == MinigameTheme.Ruinous || _lockedTheme == MinigameTheme.Ruinous)
                ? DetectInlineReelBar(track, absOffsetY, viewportHeight) : null)) is Rect ruinousInlineBar)
        {
            result.BarFound = result.ReelProgressFound = true;
            result.BarLeft = absOffsetX + ruinousInlineBar.Left;
            result.BarRight = absOffsetX + ruinousInlineBar.Right;
            result.BarWidth = ruinousInlineBar.Width;
            result.BarCenter = (result.BarLeft + result.BarRight) / 2.0;
            result.ResolvedTheme = MinigameTheme.Ruinous;
        }
        if (!result.BarFound && result.HasLiveReel)
        {
            var dimBar = DetectGeometricReelBar(track, absOffsetY, viewportHeight)
                ?? DetectDimReelBar(track, absOffsetY, viewportHeight)
                ?? DetectInlineReelBar(track, absOffsetY, viewportHeight);
            if (!dimBar.HasValue && result.ReelProgressFound)
                dimBar = DetectDimReelBar(track, absOffsetY, viewportHeight, cyan: true);
            if (dimBar is Rect bar)
            {
                result.BarFound = true;
                result.BarLeft = absOffsetX + bar.Left;
                result.BarRight = absOffsetX + bar.Right;
                result.BarCenter = (result.BarLeft + result.BarRight) / 2.0;
                result.BarWidth = bar.Width;
                result.ResolvedTheme = MinigameTheme.Ruinous;
                if (result.AnnotatedFrame != null)
                    Cv2.Rectangle(result.AnnotatedFrame, bar, Scalar.FromRgb(0, 230, 118), 2);
            }
        }
        if (theme == MinigameTheme.AutoCalibrate)
        {
            if (!_lockedTheme.HasValue || (_lockedTheme == MinigameTheme.Default && result.ResolvedTheme == MinigameTheme.Ruinous))
            {
                if (result.HasLiveReel)
                {
                    _themeMatches = _candidateTheme == result.ResolvedTheme ? _themeMatches + 1 : 1;
                    _candidateTheme = result.ResolvedTheme;
                    if (_themeMatches >= 2 || result.ResolvedTheme == MinigameTheme.Ruinous) _lockedTheme = result.ResolvedTheme;
                }
                else { _themeMatches = 0; _candidateTheme = null; }
            }
        }
        // Catch text and the displayed fish can satisfy both bar and needle
        // geometry after Glorp's track vanishes. A confirmed player catch
        // banner without a progress meter must end that false reel.
        // A blurred snowflake drifting over dark clothing passes for a tiny bar
        // with a needle. No bar this narrow has been seen without its meter.
        if (result.BarFound && !result.ReelProgressFound && result.BarWidth < viewportHeight * .06)
        {
            result.BarFound = result.FishFound = false;
            result.BarLeft = result.BarRight = result.BarWidth = result.FishX = 0;
            result.BarCenter = 0;
        }
        if (result.BarFound && !result.ReelProgressFound)
        {
            var (banner, bannerHeight) = _bannerContext ?? (crop, viewportHeight);
            result.CatchNotificationFound = DetectCatchNotification(banner, (int)bannerHeight, out bool hasLettering);
            if (result.CatchNotificationFound == true || hasLettering && DetectCompanionCatchNotification(banner, bannerHeight))
            {
                result.BarFound = result.FishFound = false;
                result.BarLeft = result.BarRight = result.BarWidth = result.FishX = 0;
                result.BarCenter = 0;
            }
        }
        return result;
    }

    private static DetectionResult ProcessGlorp(Mat crop, int offsetX, int offsetY, double height, bool debug)
    {
        var result = new DetectionResult { ResolvedTheme = MinigameTheme.Glorp };
        result.ReelProgressFound = DetectReelProgress(crop, offsetY, height, glorp: true);
        if (!result.ReelProgressFound) return result;
        // The capsule is translucent and changes with scenery. Its lime fish
        // glyph above the track remains opaque; isolate that glyph instead.
        int top = Math.Max(0, (int)(height * .745) - offsetY);
        int bottom = Math.Min(crop.Height, (int)(height * .83) - offsetY);
        if (bottom <= top) return result;
        using var iconStrip = new Mat(crop, new Rect(0, top, crop.Width, bottom - top));
        using var iconHsv = new Mat();
        using var iconMask = new Mat();
        Cv2.CvtColor(iconStrip, iconHsv, ColorConversionCodes.BGR2HSV);
        Cv2.InRange(iconHsv, new Scalar(25, 50, 120), new Scalar(65, 255, 255), iconMask);
        using var iconBridge = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(3, 3));
        Cv2.MorphologyEx(iconMask, iconMask, MorphTypes.Close, iconBridge);
        Cv2.FindContours(iconMask, out Point[][] icons, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        Rect? needle = null;
        foreach (var contour in icons)
        {
            var box = Cv2.BoundingRect(contour);
            double solidity = Cv2.ContourArea(contour) / Math.Max(1, box.Width * box.Height);
            if (box.Width < height * .04 || box.Width > height * .075
                || box.Height < height * .04 || box.Height > height * .075
                || solidity < .2 || solidity > .8 || box.Top <= 0 || box.Bottom >= iconStrip.Height) continue;
            if (needle.HasValue) return result;
            needle = box;
        }
        if (needle is not Rect fish) return result;
        result.FishFound = true;
        result.FishX = offsetX + fish.X + fish.Width / 2;
        // Sample only the control bar's central horizontal band. This excludes
        // its translucent shadow above the track and the decorative fish icon.
        Rect? FindBar(double from, double to)
        {
            int bandTop = Math.Max(0, (int)(height * from) - offsetY);
            int bandBottom = Math.Min(crop.Height, (int)(height * to) - offsetY);
            if (bandBottom <= bandTop) return null;
            using var band = new Mat(crop, new Rect(0, bandTop, crop.Width, bandBottom - bandTop));
            using var bandHsv = new Mat();
            using var brown = new Mat();
            using var lime = new Mat();
            Cv2.CvtColor(band, bandHsv, ColorConversionCodes.BGR2HSV);
            // Glorp's brown/olive fill has a yellow component. Pure red scenery
            // under a translucent track otherwise joins the bar across its full width.
            Cv2.InRange(bandHsv, new Scalar(5, 60, 25), new Scalar(35, 255, 150), brown);
            Cv2.InRange(bandHsv, new Scalar(25, 20, 150), new Scalar(65, 255, 255), lime);
            using var arrow = new Mat();
            Cv2.InRange(bandHsv, new Scalar(25, 30, 40), new Scalar(65, 255, 210), arrow);
            Cv2.BitwiseOr(lime, arrow, lime);
            using var greenEvidence = lime.Clone();
            Cv2.BitwiseOr(brown, lime, brown);
            using var colorOnly = brown.Clone();
            using var olive = new Mat();
            Cv2.InRange(bandHsv, new Scalar(18, 20, 25), new Scalar(65, 255, 255), olive);
            // A verified Glorp reel can flash white across its colored control bar.
            // Keep the glyph and meter prerequisites before accepting that highlight.
            Cv2.InRange(bandHsv, new Scalar(0, 0, 200), new Scalar(179, 55, 255), arrow);
            Cv2.BitwiseOr(lime, arrow, lime);
            Cv2.BitwiseOr(brown, lime, brown);
            using var barInterior = Cv2.GetStructuringElement(MorphShapes.Rect,
                new Size(Math.Max(2, (int)(height * .002)), Math.Min(band.Height, Math.Max(3, (int)(height * .008)))));
            using var bridge = Cv2.GetStructuringElement(MorphShapes.Rect,
                new Size(Math.Max(3, (int)Math.Round(height * .025)), 1));
            using var arrowBridge = Cv2.GetStructuringElement(MorphShapes.Rect,
                new Size(Math.Max(3, (int)(height * (to - from < .01 ? .006 : .045))), 1));
            Rect? FindControl(Mat source, bool colored)
            {
                using var mask = source.Clone();
                Cv2.MorphologyEx(mask, mask, MorphTypes.Open, barInterior);
                Cv2.MorphologyEx(mask, mask, MorphTypes.Close, bridge);
                Cv2.MorphologyEx(mask, mask, MorphTypes.Open, barInterior);
                using var columns = new Mat(); using var solidColumns = new Mat();
                Cv2.Reduce(mask, columns, ReduceDimension.Row, ReduceTypes.Avg, MatType.CV_32F);
                Cv2.InRange(columns, new Scalar(255 * .85), new Scalar(255), solidColumns);
                Cv2.MorphologyEx(solidColumns, solidColumns, MorphTypes.Close, arrowBridge);
                Cv2.FindContours(solidColumns, out Point[][] bars, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
                var controls = new List<(Rect Bar, double Green)>();
                foreach (var contour in bars)
                {
                    var box = Cv2.BoundingRect(contour);
                    if (box.Width < height * .06 || box.Width > height * .8 || box.Left <= 0 || box.Right >= crop.Width) continue;
                    var candidate = new Rect(box.X, 0, box.Width, bandBottom - bandTop);
                    using var color = new Mat(greenEvidence, candidate);
                    controls.Add((candidate, Cv2.CountNonZero(color) / (double)(candidate.Width * candidate.Height)));
                }
                if (controls.Count == 1 && (!colored || controls[0].Green >= .02)) return controls[0].Bar;
                if (controls.Count > 1)
                {
                    var ranked = controls.OrderByDescending(c => c.Green).ToArray();
                    if (ranked[0].Green >= .02 && ranked[0].Green - ranked[1].Green > .01) return ranked[0].Bar;
                }
                return null;
            }
            // White avatar glow can extend or duplicate a genuine colored bar.
            // Recover its colored boundaries first, reserving white for real flashes.
            return FindControl(olive, true) ?? FindControl(colorOnly, true) ?? FindControl(brown, false);
        }
        Rect? control = FindBar(.832, .875);
        // The control extends below the track outline. Its lower edge excludes
        // tinted scenery inside the track; intersect both observations so avatar
        // glow outside that edge cannot widen an otherwise valid control either.
        Rect? edge = FindBar(.875, .878);
        if (edge is Rect lip)
        {
            if (control is Rect center)
            {
                int left = Math.Max(center.Left, lip.Left), right = Math.Min(center.Right, lip.Right);
                if (right - left >= height * .06) control = new Rect(left, 0, right - left, center.Height);
            }
            else control = lip;
        }
        // Glorp's strike animation tilts and narrows the bright bar. Isolate its
        // horizontal body so the vertical strike beam cannot distort its bounds.
        int brightTop = Math.Max(0, (int)(height * .81) - offsetY);
        int brightBottom = Math.Min(crop.Height, (int)(height * .90) - offsetY);
        if (brightBottom > brightTop)
        {
            using var strip = new Mat(crop, new Rect(0, brightTop, crop.Width, brightBottom - brightTop));
            using var hsv = new Mat(); using var mask = new Mat();
            Cv2.CvtColor(strip, hsv, ColorConversionCodes.BGR2HSV);
            Cv2.InRange(hsv, new Scalar(25, 20, 150), new Scalar(65, 255, 255), mask);
            using var body = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(Math.Max(3, (int)(height * .08)), 3));
            Cv2.MorphologyEx(mask, mask, MorphTypes.Open, body);
            Cv2.FindContours(mask, out Point[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
            var bodies = new List<Rect>();
            foreach (var contour in contours)
            {
                var box = Cv2.BoundingRect(contour);
                var rotated = Cv2.MinAreaRect(contour);
                double thickness = Math.Min(rotated.Size.Width, rotated.Size.Height);
                double solidity = Cv2.ContourArea(contour) / Math.Max(1, rotated.Size.Width * rotated.Size.Height);
                if (box.Width >= height * .10 && box.Width <= height * .8 && thickness >= height * .035
                    && thickness <= height * .065 && solidity >= .9
                    && Math.Abs(offsetY + brightTop + box.Y + box.Height / 2.0 - height * .855) <= height * .025)
                    bodies.Add(box);
            }
            if (bodies.Count == 1) control = bodies[0];
        }
        if (control is Rect bar)
        {
            result.BarFound = true;
            result.BarLeft = offsetX + bar.Left;
            result.BarRight = offsetX + bar.Right;
            result.BarWidth = bar.Width;
            result.BarCenter = (result.BarLeft + result.BarRight) / 2.0;
            if (debug)
            {
                result.AnnotatedFrame = crop.Clone();
                Cv2.Rectangle(result.AnnotatedFrame, new Rect(bar.X, Math.Max(0, (int)(height * .832) - offsetY), bar.Width, bar.Height), Scalar.LimeGreen, 2);
                Cv2.Rectangle(result.AnnotatedFrame, new Rect(fish.X, top + fish.Y, fish.Width, fish.Height), Scalar.Red, 2);
            }
        }
        return result;
    }

    // Doomsekkar's bar width follows the player's Control stat (514 px at
    // 1369 px tall without it, ~1020 px with +0.2). Pumpkin bombs and the
    // capture edge can hide one end, so the last fully visible width is kept.
    private DoomsekkarBarState _doomBar = new();

    private DetectionResult ProcessDoomsekkar(Mat crop, int offsetX, int offsetY, double height, bool debug)
    {
        var result = new DetectionResult { ResolvedTheme = MinigameTheme.Doomsekkar };

        // 1. Minigame Presence Verification: The Doomsekkar minigame MUST contain its purple body + lime rails
        int bTop = Math.Max(0, (int)(height * 0.81) - offsetY);
        int bBottom = Math.Min(crop.Height, (int)(height * 0.88) - offsetY);
        if (bBottom <= bTop) return result;

        using var bStrip = new Mat(crop, new Rect(0, bTop, crop.Width, bBottom - bTop));
        using var bHsv = new Mat();
        using var purple = new Mat();
        using var lime = new Mat();
        using var combined = new Mat();
        Cv2.CvtColor(bStrip, bHsv, ColorConversionCodes.BGR2HSV);

        Cv2.InRange(bHsv, new Scalar(120, 30, 110), new Scalar(165, 255, 255), purple);
        Cv2.InRange(bHsv, new Scalar(35, 40, 90), new Scalar(85, 255, 255), lime);

        int purplePixels = Cv2.CountNonZero(purple);
        int limePixels = Cv2.CountNonZero(lime);
        if (purplePixels < height * 0.15 || limePixels * 1.5 < height * 0.05)
        {
            // Minigame has disappeared; reel has concluded
            return result;
        }

        double railMinX = (crop.Width / 2.0) - (height * 0.548);
        double railMaxX = (crop.Width / 2.0) + (height * 0.548);

        // Verification of lime boundary rails:
        using var limeColSum = new Mat();
        Cv2.Reduce(lime, limeColSum, ReduceDimension.Row, ReduceTypes.Avg, MatType.CV_32F);
        float maxLeftRail = 0, maxRightRail = 0;
        int railPad = Math.Max(2, (int)(height * 0.025));
        int leftRailIdx = (int)Math.Round(railMinX);
        int rightRailIdx = (int)Math.Round(railMaxX - 5);
        for (int dx = -railPad; dx <= railPad; dx++)
        {
            int lx = leftRailIdx + dx;
            if (lx >= 0 && lx < crop.Width) maxLeftRail = Math.Max(maxLeftRail, limeColSum.At<float>(0, lx));
            int rx = rightRailIdx + dx;
            if (rx >= 0 && rx < crop.Width) maxRightRail = Math.Max(maxRightRail, limeColSum.At<float>(0, rx));
        }

        if (maxLeftRail < 10 || maxRightRail < 10)
        {
            return result;
        }

        // 2. Progress Bar Detection (Neon Green Strip: 0.90 to 0.94 of viewport height)
        int pTop = Math.Max(0, (int)(height * 0.90) - offsetY);
        int pBottom = Math.Min(crop.Height, (int)(height * 0.94) - offsetY);
        if (pBottom > pTop)
        {
            using var pStrip = new Mat(crop, new Rect(0, pTop, crop.Width, pBottom - pTop));
            using var pHsv = new Mat();
            using var pMask = new Mat();
            Cv2.CvtColor(pStrip, pHsv, ColorConversionCodes.BGR2HSV);
            Cv2.InRange(pHsv, new Scalar(35, 90, 90), new Scalar(85, 255, 255), pMask);

            using var pBridge = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(Math.Max(3, (int)Math.Round(height * 0.035)), 1));
            Cv2.MorphologyEx(pMask, pMask, MorphTypes.Close, pBridge);
            Cv2.FindContours(pMask, out Point[][] pContours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);

            foreach (var contour in pContours)
            {
                var box = Cv2.BoundingRect(contour);
                double solidity = Cv2.ContourArea(contour) / Math.Max(1.0, (box.Width - 1) * (box.Height - 1));
                if (box.Width >= height * 0.015 && box.Width <= height * 0.60
                    && box.Height >= height * 0.005 && box.Height <= height * 0.022
                    && solidity >= 0.70
                    && Math.Abs(box.Left - railMinX) <= height * 0.06)
                {
                    result.ReelProgressFound = true;
                    break;
                }
            }
        }
        // The current meter is a purple frame (about 0.73 h wide, starting about
        // 0.36 h left of centre) whose fill runs magenta to green, so a green
        // strip at the rail never appears while progress is low.
        if (!result.ReelProgressFound) result.ReelProgressFound = FindDoomsekkarMeter(crop, offsetY, height);

        // 3. Fish Target (Green Pumpkin Flame/Contour + Black Stalk Projection)
        int fTop = 0;
        int fBottom = Math.Min(crop.Height, (int)(height * 0.82) - offsetY);
        if (fBottom > fTop)
        {
            using var fStrip = new Mat(crop, new Rect(0, fTop, crop.Width, fBottom - fTop));
            using var fHsv = new Mat();
            Cv2.CvtColor(fStrip, fHsv, ColorConversionCodes.BGR2HSV);

            // Black stalk mask: V <= 60
            using var blackMask = new Mat();
            Cv2.InRange(fHsv, new Scalar(0, 0, 0), new Scalar(179, 255, 60), blackMask);
            using var vColSum = new Mat();
            Cv2.Reduce(blackMask, vColSum, ReduceDimension.Row, ReduceTypes.Avg, MatType.CV_32F);

            // Green contour near top of crop (pumpkin base / flame / leaf)
            using var topStrip = new Mat(fHsv, new Rect(0, 0, crop.Width, Math.Min(fStrip.Height, (int)(height * 0.045))));
            using var topGreen = new Mat();
            Cv2.InRange(topStrip, new Scalar(35, 60, 60), new Scalar(85, 255, 255), topGreen);
            Cv2.FindContours(topGreen, out Point[][] gContours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);

            double bestFishScore = 0;
            double detectedX = 0;
            float bestStalkVal = 0;
            foreach (var c in gContours)
            {
                var box = Cv2.BoundingRect(c);
                double area = Cv2.ContourArea(c);
                if (box.Width >= height * 0.02 && box.Height >= height * 0.008 && area >= 50)
                {
                    double cx = box.X + box.Width / 2.0;
                    int xStart = Math.Max(0, (int)(cx - height * 0.02));
                    int xEnd = Math.Min(crop.Width - 1, (int)(cx + height * 0.02));
                    float maxStalk = 0;
                    int bestStalkX = (int)cx;
                    for (int x = xStart; x <= xEnd; x++)
                    {
                        float val = vColSum.At<float>(0, x);
                        if (val > maxStalk) { maxStalk = val; bestStalkX = x; }
                    }

                    double score = area + (maxStalk > 100 ? 5000 : maxStalk * 20);
                    if (score > bestFishScore)
                    {
                        bestFishScore = score;
                        detectedX = (maxStalk > 120) ? bestStalkX : cx;
                        bestStalkVal = maxStalk;
                    }
                }
            }

            // The stalk itself is near-black (V <= 35) and runs most of the strip.
            // It is the steadiest mark: the pumpkin's top can be on fire instead
            // of green, and falling bombs have green outlines of their own.
            using var stalkMask = new Mat();
            Cv2.InRange(fHsv, new Scalar(0, 0, 0), new Scalar(179, 255, 35), stalkMask);
            using var stalkCols = new Mat();
            Cv2.Reduce(stalkMask, stalkCols, ReduceDimension.Row, ReduceTypes.Avg, MatType.CV_32F);
            // It also reaches down to the bar, unlike dark spots higher up.
            using var stalkLower = new Mat(stalkMask, new Rect(0, stalkMask.Height / 2, stalkMask.Width, stalkMask.Height - stalkMask.Height / 2));
            using var lowerCols = new Mat();
            Cv2.Reduce(stalkLower, lowerCols, ReduceDimension.Row, ReduceTypes.Avg, MatType.CV_32F);
            // It is narrow, so dark scenery (rocks, shadow) is ruled out by
            // requiring the columns a little to either side to be much lighter.
            int stalkSide = Math.Max(4, (int)(height * 0.02));
            int stalkX = -1; float stalkBest = 0;
            for (int x = 0; x < crop.Width; x++)
            {
                float v = stalkCols.At<float>(0, x);
                if (v < 90 || lowerCols.At<float>(0, x) < 90) continue;
                // At the capture edge only the inner side can be checked.
                float side = Math.Max(x >= stalkSide ? stalkCols.At<float>(0, x - stalkSide) : 0,
                    x + stalkSide < crop.Width ? stalkCols.At<float>(0, x + stalkSide) : 0);
                if (v - side >= 60 && v - side > stalkBest) { stalkBest = v - side; stalkX = x; }
            }
            // A green pumpkin with a strong stalk under it is still preferred:
            // the stalk can bend, which spreads it over several columns.
            float pumpkinStalk = 0;
            for (int x = Math.Max(0, (int)(detectedX - stalkSide)); x <= Math.Min(crop.Width - 1, (int)(detectedX + stalkSide)); x++)
                pumpkinStalk = Math.Max(pumpkinStalk, stalkCols.At<float>(0, x));
            bool pumpkinAnchored = bestFishScore > 0 && pumpkinStalk >= 60 && detectedX >= railMinX - height * 0.04 && detectedX <= railMaxX + height * 0.04;
            if (!pumpkinAnchored && stalkX >= 0 && stalkX >= railMinX - height * 0.04 && stalkX <= railMaxX + height * 0.04)
            {
                result.FishFound = true;
                result.FishX = offsetX + stalkX;
            }
            // A valid pumpkin fish glyph must be anchored to a dark stalk
            else if (bestFishScore > 0 && bestStalkVal >= 50 && detectedX >= railMinX - height * 0.04 && detectedX <= railMaxX + height * 0.04)
            {
                result.FishFound = true;
                result.FishX = offsetX + (int)Math.Round(detectedX);
            }
            else
            {
                // Starburst / bright glowing event / shiny fish fallback
                using var brightMask = new Mat();
                Cv2.InRange(fHsv, new Scalar(0, 0, 200), new Scalar(179, 85, 255), brightMask);
                using var limeGlow = new Mat();
                Cv2.InRange(fHsv, new Scalar(35, 30, 180), new Scalar(85, 255, 255), limeGlow);
                using var starMask = new Mat();
                Cv2.BitwiseOr(brightMask, limeGlow, starMask);

                using var k = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(Math.Max(5, (int)(height * 0.015)), Math.Max(5, (int)(height * 0.015))));
                Cv2.MorphologyEx(starMask, starMask, MorphTypes.Close, k);

                Cv2.FindContours(starMask, out Point[][] sContours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
                double bestStarArea = 0;
                Rect bestStarRect = default;
                foreach (var sc in sContours)
                {
                    var sb = Cv2.BoundingRect(sc);
                    double sArea = Cv2.ContourArea(sc);
                    if (sb.Width >= height * 0.025 && sb.Height >= height * 0.025 && sArea >= 250)
                    {
                        if (sArea > bestStarArea)
                        {
                            bestStarArea = sArea;
                            bestStarRect = sb;
                        }
                    }
                }

                if (bestStarArea > 0)
                {
                    double starX = bestStarRect.X + bestStarRect.Width / 2.0;
                    if (starX >= railMinX - height * 0.04 && starX <= railMaxX + height * 0.04)
                    {
                        result.FishFound = true;
                        result.FishX = offsetX + (int)Math.Round(starX);
                    }
                }
            }
        }

        // 4. Control Bar Extraction
        // The bar is a bright purple body over the dark purple track (V ~50), and
        // its width follows the player's Control stat, so it is measured rather
        // than assumed. Pumpkin bombs are the same purple but hang below the
        // bar; their columns neither extend nor end the bar.
        if (result.FishFound || result.ReelProgressFound)
        {
            var bar = MeasureDoomsekkarBar(crop, offsetY, height, _doomBar);
            if (bar is { } b)
            {
                result.BarFound = true;
                result.BarLeft = offsetX + b.Left;
                result.BarRight = offsetX + b.Right;
                result.BarWidth = b.Right - b.Left;
                result.BarCenter = (result.BarLeft + result.BarRight) / 2.0;
            }
        }

        if (!result.FishFound && !result.BarFound)
        {
            return result;
        }

        if (debug)
        {
            result.AnnotatedFrame = crop.Clone();
            if (result.BarFound)
            {
                int bH = Math.Max(10, bBottom - bTop);
                Cv2.Rectangle(result.AnnotatedFrame, new Rect(result.BarLeft - offsetX, bTop, result.BarWidth, bH), Scalar.FromRgb(168, 85, 247), 2);
            }
            if (result.FishFound)
            {
                Cv2.Line(result.AnnotatedFrame, new Point(result.FishX - offsetX, 0), new Point(result.FishX - offsetX, crop.Height), Scalar.FromRgb(34, 197, 94), 2);
            }
        }

        return result;
    }

    private static Mat DoomsekkarPurple(Mat bgr)
    {
        using var hsv = new Mat();
        Cv2.CvtColor(bgr, hsv, ColorConversionCodes.BGR2HSV);
        var mask = new Mat();
        Cv2.InRange(hsv, new Scalar(120, 60, 110), new Scalar(170, 255, 255), mask);
        return mask;
    }

    /// <summary>
    /// Finds the Doomsekkar progress meter by its solid purple frame border:
    /// a row with an unbroken purple run of at least half the viewport height
    /// starting about 0.36 h left of the capture centre.
    /// </summary>
    internal static bool FindDoomsekkarMeter(Mat crop, int offsetY, double height)
    {
        int top = Math.Max(0, (int)(height * 0.915) - offsetY);
        int bottom = Math.Min(crop.Height, (int)(height * 0.965) - offsetY);
        if (bottom - top < 3) return false;
        using var strip = new Mat(crop, new Rect(0, top, crop.Width, bottom - top));
        using var purple = DoomsekkarPurple(strip);
        int gapAllowed = Math.Max(2, (int)(height * 0.02));
        double expectedLeft = crop.Width / 2.0 - height * 0.362;
        var idx = purple.GetGenericIndexer<byte>();
        for (int y = 0; y < purple.Height; y++)
        {
            int runStart = -1, lastOn = -1;
            for (int x = 0; x <= purple.Width; x++)
            {
                bool on = x < purple.Width && idx[y, x] != 0;
                if (on)
                {
                    if (runStart < 0 || x - lastOn > gapAllowed) runStart = x;
                    lastOn = x;
                    continue;
                }
                if (runStart >= 0 && (x == purple.Width || x - lastOn > gapAllowed))
                {
                    if (lastOn - runStart >= height * 0.5 && Math.Abs(runStart - expectedLeft) <= height * 0.07)
                        return true;
                    runStart = -1;
                }
            }
        }
        return false;
    }

    internal readonly record struct DoomsekkarBar(int Left, int Right);

    /// <summary>
    /// Measures the Doomsekkar control bar in crop coordinates. Columns under a
    /// pumpkin bomb are unknown: they join bar columns on both sides but never
    /// end the bar. An end hidden by a bomb or cut off by the capture edge takes
    /// the last fully visible width.
    /// </summary>
    internal static DoomsekkarBar? MeasureDoomsekkarBar(Mat crop, int offsetY, double height, DoomsekkarBarState state)
    {
        int bandTop = Math.Max(0, (int)(height * 0.80) - offsetY);
        int bandBottom = Math.Min(crop.Height, (int)(height * 0.905) - offsetY);
        if (bandBottom - bandTop < 10) return null;
        using var band = new Mat(crop, new Rect(0, bandTop, crop.Width, bandBottom - bandTop));
        using var purple = DoomsekkarPurple(band);
        using var bandHsv = new Mat();
        using var lime = new Mat();
        Cv2.CvtColor(band, bandHsv, ColorConversionCodes.BGR2HSV);
        // The bar's outline and teeth, and a fading bomb, are lime green.
        Cv2.InRange(bandHsv, new Scalar(35, 40, 90), new Scalar(85, 255, 255), lime);
        using var any = new Mat();
        Cv2.BitwiseOr(purple, lime, any);
        int w = purple.Width, h = purple.Height;
        var idx = purple.GetGenericIndexer<byte>();
        var anyIdx = any.GetGenericIndexer<byte>();
        // Bombs are a paler lavender than the bar, with a lime mouth.
        using var pale = new Mat();
        Cv2.InRange(bandHsv, new Scalar(115, 25, 100), new Scalar(170, 255, 255), pale);
        var paleIdx = pale.GetGenericIndexer<byte>();

        // Bar rows: wide purple rows (bombs alone are about 0.08 h each).
        var rowCount = new int[h];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) if (idx[y, x] != 0) rowCount[y]++;
        // A row of bombs can be as wide as a short bar; the bar's rows are wider.
        double wideRow = Math.Max(height * 0.28, rowCount.DefaultIfEmpty(0).Max() * 0.6);
        int bestTop = -1, bestBottom = -1, runTop = -1, gap = 0;
        for (int y = 0; y <= h; y++)
        {
            bool wide = y < h && rowCount[y] >= wideRow;
            if (wide) { if (runTop < 0) runTop = y; gap = 0; continue; }
            if (runTop >= 0 && y < h && ++gap <= 2) continue;
            if (runTop >= 0)
            {
                int end = y - gap;
                if (end - runTop > bestBottom - bestTop) { bestTop = runTop; bestBottom = end; }
                runTop = -1; gap = 0;
            }
        }
        int barH = bestBottom - bestTop;
        if (bestTop < 0 || barH < height * 0.012) return MeasureDimDoomsekkarBar(bandHsv, anyIdx, paleIdx, height, state);

        int coreTop = bestTop + barH / 4, coreBottom = Math.Max(coreTop + 1, bestBottom - barH / 4);
        // Bombs hang about 0.025 h below the bar; the bar's pale lower edge ends sooner.
        int margin = Math.Max(6, (int)(height * 0.012)), probe = Math.Max(6, (int)(height * 0.010));
        int belowTop = Math.Min(h, bestBottom + margin), belowBottom = Math.Min(h, belowTop + probe);
        int aboveBottom = Math.Max(0, bestTop - margin), aboveTop = Math.Max(0, aboveBottom - probe);

        // 'B' bar, 'P' bomb (purple beyond the bar's rows), 'N' neither.
        var kind = new char[w];
        for (int x = 0; x < w; x++)
        {
            int core = 0, below = 0, above = 0;
            for (int y = coreTop; y < coreBottom; y++) if (anyIdx[y, x] != 0) core++;
            for (int y = belowTop; y < belowBottom; y++) if (paleIdx[y, x] != 0 || anyIdx[y, x] != 0) below++;
            for (int y = aboveTop; y < aboveBottom; y++) if (paleIdx[y, x] != 0) above++;
            bool bomb = belowBottom > belowTop && below * 10 >= (belowBottom - belowTop) * 4;
            kind[x] = bomb ? 'P' : core * 2 >= coreBottom - coreTop ? 'B' : 'N';
        }
        // Only bomb-wide purple counts: the bar's own end caps rise a few pixels
        // past its rows. A bomb's round sides reach the bar rows but not the
        // probe rows, so each bomb is widened before use.
        int pad = Math.Max(2, (int)(height * 0.02));
        int minBomb = Math.Max(4, (int)(height * 0.03));
        var bombCols = new bool[w];
        for (int x = 0; x < w;)
        {
            if (kind[x] != 'P') { x++; continue; }
            int end = x; while (end < w && kind[end] == 'P') end++;
            if (end - x >= minBomb) for (int i = x; i < end; i++) bombCols[i] = true;
            else for (int i = x; i < end; i++) kind[i] = 'B';
            x = end;
        }
        for (int x = 0; x < w; x++)
            if (bombCols[x])
                for (int i = Math.Max(0, x - pad); i <= Math.Min(w - 1, x + pad); i++) kind[i] = 'P';

        int maxGap = Math.Max(3, (int)(height * 0.035));
        DoomsekkarBar? best = null; int bestCount = 0;
        for (int x = 0; x < w;)
        {
            if (kind[x] != 'B') { x++; continue; }
            int left = x, right = x + 1, count = 0, nGap = 0;
            for (int i = x; i < w; i++)
            {
                if (kind[i] == 'B') { count++; right = i + 1; nGap = 0; }
                else if (kind[i] == 'N' && ++nGap > maxGap) break;
            }
            if (count > bestCount) { bestCount = count; best = new DoomsekkarBar(left, right); }
            x = right + 1;
        }
        if (best is not { } found || bestCount < height * 0.12) return null;

        // A bomb's arms and outline are lime and reach the bar's rows beside it,
        // so a short stretch of bar columns that ends at a bomb belongs to it.
        int armMax = Math.Max(4, (int)(height * 0.04));
        // A stretch between two bombs is bar, and so is one at the capture edge,
        // but not one with the bomb's body or arms above it as well.
        int CoveredAbove(int from, int to)
        {
            int n = 0;
            for (int x = from; x < to; x++)
            {
                int a = 0;
                for (int y = aboveTop; y < aboveBottom; y++) if (paleIdx[y, x] != 0 || anyIdx[y, x] != 0) a++;
                if (aboveBottom > aboveTop && a * 10 >= (aboveBottom - aboveTop) * 4) n++;
            }
            return n;
        }
        int TrimLeft(int left, int right)
        {
            if (left <= 1 || kind[left - 1] == 'P') return left;
            int i = left;
            while (i < right && kind[i] != 'P') i++;
            if (i >= right || i - left > armMax || CoveredAbove(left, i) * 2 < i - left) return left;
            while (i < right && kind[i] != 'B') i++;
            return i;
        }
        int TrimRight(int left, int right)
        {
            if (right >= w - 1 || kind[right] == 'P') return right;
            int i = right - 1;
            while (i >= left && kind[i] != 'P') i--;
            if (i < left || right - 1 - i > armMax || CoveredAbove(i + 1, right) * 2 < right - 1 - i) return right;
            while (i >= left && kind[i] != 'B') i--;
            return i + 1;
        }
        // A sliver of vine or track a short gap away from the bar is not its end.
        int minSegment = Math.Max(3, (int)(height * 0.02));
        while (true)
        {
            int end = found.Left; while (end < found.Right && kind[end] == 'B') end++;
            if (end - found.Left >= minSegment || end >= found.Right || kind[end] != 'N') break;
            int next = end; while (next < found.Right && kind[next] == 'N') next++;
            if (next >= found.Right || kind[next] != 'B') break;
            found = found with { Left = next };
        }
        while (true)
        {
            int start = found.Right; while (start > found.Left && kind[start - 1] == 'B') start--;
            if (found.Right - start >= minSegment || start <= found.Left || kind[start - 1] != 'N') break;
            int prev = start; while (prev > found.Left && kind[prev - 1] == 'N') prev--;
            if (prev <= found.Left || kind[prev - 1] != 'B') break;
            found = found with { Right = prev };
        }
        int trimmedLeft = TrimLeft(found.Left, found.Right);
        int trimmedRight = TrimRight(trimmedLeft, found.Right);
        if (trimmedRight - trimmedLeft < height * 0.12) return null;
        var bar = new DoomsekkarBar(trimmedLeft, trimmedRight);
        // Until a whole bar has been seen, assume the width of a bar with no
        // Control stat.
        if (state.Height != height) { state.Height = height; state.Learned = state.Candidate = 0; state.PrevLeft = null; }
        if (state.Learned <= 0) state.Learned = Math.Round(height * 0.3755);

        // How far each end could really reach: to the far side of an adjacent
        // bomb, or anywhere past the capture edge. Zero means the end is seen.
        const int Unbounded = 1 << 20;
        int ReachLeft()
        {
            if (bar.Left <= 1) return Unbounded;
            int i = bar.Left - 1, skipped = 0;
            while (i >= 0 && kind[i] != 'P' && skipped < pad) { i--; skipped++; }
            if (i < 0 || kind[i] != 'P') return 0;
            while (i >= 0 && kind[i] == 'P') i--;
            return i < 0 ? Unbounded : bar.Left - (i + 1);
        }
        int ReachRight()
        {
            if (bar.Right >= w - 1) return Unbounded;
            int i = bar.Right, skipped = 0;
            while (i < w && kind[i] != 'P' && skipped < pad) { i++; skipped++; }
            if (i >= w || kind[i] != 'P') return 0;
            while (i < w && kind[i] == 'P') i++;
            return i >= w ? Unbounded : i - bar.Right;
        }
        int reachL = ReachLeft(), reachR = ReachRight();
        int width = bar.Right - bar.Left;

        DoomsekkarBar resultBar = bar;
        if (reachL == 0 && reachR == 0)
        {
            // Two agreeing frames, so one misread end cannot set the width.
            if (width >= height * 0.15 && width <= height * 1.25)
            {
                if (Math.Abs(width - state.Candidate) <= width * 0.03) state.Learned = width;
                state.Candidate = width;
            }
        }
        else if (state.Learned > width)
        {
            int missing = (int)Math.Round(state.Learned) - width;
            if (reachL == 0) resultBar = bar with { Right = bar.Right + Math.Min(missing, reachR) };
            else if (reachR == 0) resultBar = bar with { Left = bar.Left - Math.Min(missing, reachL) };
            else
            {
                // Both ends hidden: keep the left end where it was last seen if
                // that is still possible, otherwise split the difference.
                int left = state.PrevLeft is int prev && prev <= bar.Left && prev >= bar.Left - reachL
                    ? prev : bar.Left - Math.Min(reachL, missing / 2);
                int right = Math.Max(bar.Right, Math.Min(left + (int)Math.Round(state.Learned), bar.Right + reachR));
                resultBar = new DoomsekkarBar(left, right);
            }
        }
        state.PrevLeft = resultBar.Left;
        return resultBar;
    }

    /// <summary>
    /// While the fish is outside it the bar dims to nearly the track's colour
    /// (V ~95 against ~60), too close for a fixed threshold. Using the last full
    /// width, this places the window of that width that is brightest relative to
    /// the rest of the track. Bomb columns count as neither.
    /// </summary>
    private static DoomsekkarBar? MeasureDimDoomsekkarBar(Mat bandHsv, Mat.Indexer<byte> anyIdx, Mat.Indexer<byte> paleIdx,
        double height, DoomsekkarBarState state)
    {
        int full = (int)Math.Round(state.Learned);
        if (full <= 0) return null;
        int w = bandHsv.Width, h = bandHsv.Height;
        using var track = new Mat();
        Cv2.InRange(bandHsv, new Scalar(120, 90, 35), new Scalar(150, 255, 255), track);
        var tIdx = track.GetGenericIndexer<byte>();
        int top = -1, bottom = -1, runTop = -1;
        for (int y = 0; y <= h; y++)
        {
            int count = 0;
            if (y < h) for (int x = 0; x < w; x++) if (tIdx[y, x] != 0) count++;
            if (y < h && count >= w * 0.6) { if (runTop < 0) runTop = y; continue; }
            if (runTop >= 0 && y - runTop > bottom - top) { top = runTop; bottom = y; }
            runTop = -1;
        }
        int rows = bottom - top;
        if (top < 0 || rows < height * 0.012) return null;
        int coreTop = top + rows / 4, coreBottom = Math.Max(coreTop + 1, bottom - rows / 4);
        int margin = Math.Max(6, (int)(height * 0.012)), probe = Math.Max(6, (int)(height * 0.010));
        int belowTop = Math.Min(h, bottom + margin), belowBottom = Math.Min(h, belowTop + probe);

        var vIdx = bandHsv.GetGenericIndexer<Vec3b>();
        var score = new double[w];
        var bomb = new bool[w];
        for (int x = 0; x < w; x++)
        {
            int below = 0; double v = 0;
            for (int y = belowTop; y < belowBottom; y++) if (paleIdx[y, x] != 0 || anyIdx[y, x] != 0) below++;
            bomb[x] = belowBottom > belowTop && below * 10 >= (belowBottom - belowTop) * 4;
            for (int y = coreTop; y < coreBottom; y++) v += vIdx[y, x].Item2;
            score[x] = v / (coreBottom - coreTop);
        }
        int pad = Math.Max(2, (int)(height * 0.02));
        var hidden = new bool[w];
        for (int x = 0; x < w; x++)
            if (bomb[x]) for (int i = Math.Max(0, x - pad); i <= Math.Min(w - 1, x + pad); i++) hidden[i] = true;
        var visible = Enumerable.Range(0, w).Where(x => !hidden[x]).Select(x => score[x]).OrderBy(s => s).ToArray();
        if (visible.Length < w / 4) return null;
        double baseline = visible[visible.Length / 2];

        var excess = new double[w + 1];
        var seen = new int[w + 1];
        for (int x = 0; x < w; x++)
        {
            excess[x + 1] = excess[x] + (hidden[x] ? 0 : score[x] - baseline);
            seen[x + 1] = seen[x] + (hidden[x] ? 0 : 1);
        }
        int minVisible = (int)(height * 0.15);
        int bestLeft = 0; double bestExcess = double.MinValue;
        for (int left = minVisible - full; left <= w - minVisible; left++)
        {
            int a = Math.Max(0, left), b = Math.Min(w, left + full);
            double e = excess[b] - excess[a];
            if (e > bestExcess) { bestExcess = e; bestLeft = left; }
        }
        int ia = Math.Max(0, bestLeft), ib = Math.Min(w, bestLeft + full);
        int inside = seen[ib] - seen[ia], outside = seen[w] - inside;
        if (inside < minVisible / 2 || outside < minVisible / 2) return null;
        double sumAll = 0; for (int x = 0; x < w; x++) if (!hidden[x]) sumAll += score[x];
        double sumIn = excess[ib] - excess[ia] + inside * baseline;
        double contrast = sumIn / inside - (sumAll - sumIn) / outside;
        if (contrast < 12) return null;
        return new DoomsekkarBar(bestLeft, bestLeft + full);
    }

    internal sealed class DoomsekkarBarState
    {
        public double Height, Learned, Candidate;
        public int? PrevLeft;
    }

    private static bool DetectReelProgress(Mat crop, int offsetY, double viewportHeight, bool glorp = false, bool fillOnly = false)
        => FindReelProgress(crop,offsetY,viewportHeight,glorp,fillOnly).HasValue;

    public static double? MeasureReelProgressFill(Mat crop, int offsetY, double viewportHeight, MinigameTheme theme=MinigameTheme.Default)
    {
        if(crop.Empty() || viewportHeight<200) return null;
        if(theme==MinigameTheme.Oppressor) return OppressorReelDetector.MeasureFill(crop, offsetY, viewportHeight);
        if(theme==MinigameTheme.Noiseform) return NoiseformReelDetector.MeasureFill(crop, offsetY, viewportHeight);
        if(theme==MinigameTheme.NeverAfter) return NeverAfterReelDetector.MeasureFill(crop, offsetY, viewportHeight);
        if(theme==MinigameTheme.FallenDivinity)return FallenDivinityReelDetector.MeasureFill(crop,offsetY,viewportHeight);
        if(theme==MinigameTheme.Fabulous)return FabulousReelDetector.MeasureFill(crop,offsetY,viewportHeight);
        if(theme==MinigameTheme.LemonadeSerenade)return LemonadeSerenadeReelDetector.MeasureFill(crop,offsetY,viewportHeight);
        if(theme==MinigameTheme.HalibutHarpoon)return HalibutReelDetector.MeasureFill(crop,offsetY,viewportHeight);
        if(theme==MinigameTheme.Fairylight)return FairylightReelDetector.MeasureFill(crop,offsetY,viewportHeight);
        if(theme==MinigameTheme.PinionsAria)return PinionsAriaReelDetector.MeasureFill(crop,offsetY,viewportHeight);
        if(theme is MinigameTheme.Duskwire or MinigameTheme.RandomRod)
            return MeasureBlackReelFill(crop, offsetY, viewportHeight, theme == MinigameTheme.RandomRod ? 8 : 50);
        var fill=FindReelProgress(crop,offsetY,viewportHeight,false,true)
            ?? FindReelProgress(crop,offsetY,viewportHeight,true,true);
        return fill is { } box ? (box.Width+BurningFillWidth(crop,offsetY,viewportHeight,box))/viewportHeight : null;
    }

    /// <summary>
    /// A fire effect fades the leading part of the white fill to orange. Counting
    /// only the white made progress appear to fall and then pause for up to 2 s.
    /// Returns the pixels of burning fill directly after the white part.
    /// </summary>
    private static int BurningFillWidth(Mat crop, int offsetY, double viewportHeight, Rect white)
    {
        int top=Math.Max(0,(int)(viewportHeight*.90)-offsetY)+white.Y;
        int limit=Math.Min(crop.Width,white.Left+(int)(viewportHeight*.56));
        if(white.Right>=limit || white.Height<3) return 0;
        using var ahead=new Mat(crop,new Rect(white.Right,top+1,limit-white.Right,white.Height-2)&new Rect(0,0,crop.Width,crop.Height));
        if(ahead.Empty()) return 0;
        using var hsv=new Mat();using var orange=new Mat();
        Cv2.CvtColor(ahead,hsv,ColorConversionCodes.BGR2HSV);
        // Bright orange only: snow or haze behind the meter must not extend it.
        Cv2.InRange(hsv,new Scalar(5,20,150),new Scalar(22,255,255),orange);
        int end=0,gap=0,allowed=Math.Max(2,(int)Math.Round(viewportHeight*.004));
        for(int x=0;x<orange.Width && gap<=allowed;x++)
        {
            using var column=orange.Col(x);
            if(Cv2.CountNonZero(column)*2>=orange.Height) { end=x+1; gap=0; }
            else gap++;
        }
        return end;
    }

    private static double? MeasureBlackReelFill(Mat crop, int offsetY, double height, int maxValue)
    {
        // Duskwire can tint the fill red. Random Rod keeps it nearly pure black
        // against dark water. Both fills grow from the same measured meter origin.
        int top=Math.Max(0,(int)(height*.90)-offsetY),bottom=Math.Min(crop.Height,(int)(height*.94)-offsetY);
        if(bottom<=top)return null;
        using var strip=new Mat(crop,new Rect(0,top,crop.Width,bottom-top));
        using var hsv=new Mat();using var black=new Mat();
        Cv2.CvtColor(strip,hsv,ColorConversionCodes.BGR2HSV);
        Cv2.InRange(hsv,new Scalar(0,0,0),new Scalar(179,255,maxValue),black);
        using var interior=Cv2.GetStructuringElement(MorphShapes.Rect,new Size(3,3));
        Cv2.MorphologyEx(black,black,MorphTypes.Open,interior);
        Cv2.FindContours(black,out Point[][] fills,out _,RetrievalModes.External,ContourApproximationModes.ApproxSimple);
        foreach(var contour in fills)
        {
            var r=Cv2.BoundingRect(contour);
            if(Math.Abs(r.Left-(crop.Width/2.0-height*.274))<=height*.006
                && r.Width>=3 && r.Width<=height*.55 && r.Height>=height*.006 && r.Height<=height*.018
                && Cv2.ContourArea(contour)/Math.Max(1,(r.Width-1)*(r.Height-1))>=.9)
                return r.Width/height;
        }
        return null;
    }

    private static Rect? FindReelProgress(Mat crop, int offsetY, double viewportHeight, bool glorp, bool fillOnly)
    {
        var found = FindReelProgress(crop, offsetY, viewportHeight, glorp, fillOnly, 210);
        if (found.HasValue || glorp) return found;
        // Bright snow/haze scenery (V 200-215) behind the meter joins the
        // 210+ mask into one tall blob that fails the thickness check. The
        // white fill itself is saturated at 255, so retry with only that.
        return FindReelProgress(crop, offsetY, viewportHeight, false, fillOnly, 240);
    }

    private static Rect? FindReelProgress(Mat crop, int offsetY, double viewportHeight, bool glorp, bool fillOnly, int minValue)
    {
        int top = Math.Max(0, (int)(viewportHeight * .90) - offsetY);
        int bottom = Math.Min(crop.Height, (int)(viewportHeight * .94) - offsetY);
        if (bottom <= top) return null;
        using var strip = new Mat(crop, new Rect(0, top, crop.Width, bottom - top));
        using var hsv = new Mat();
        using var mask = new Mat();
        Cv2.CvtColor(strip, hsv, ColorConversionCodes.BGR2HSV);
        if (glorp)
            Cv2.InRange(hsv, new Scalar(25, 40, 90), new Scalar(65, 255, 255), mask);
        else
            Cv2.InRange(hsv, new Scalar(0, 0, minValue), new Scalar(179, 40, 255), mask);
        if (fillOnly)
        {
            // Remove broken one-pixel meter outlines before validating the
            // solid fill. Tilted UI can otherwise attach them to a short fill.
            using var interior = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(3, 3));
            Cv2.MorphologyEx(mask, mask, MorphTypes.Open, interior);
        }
        // A diagonal red game effect can split the white progress fill. Bridge
        // only short horizontal gaps; retain the anchor/height/rectangle checks.
        using var progressBridge = Cv2.GetStructuringElement(MorphShapes.Rect,
            new Size(Math.Max(3, (int)Math.Round(viewportHeight * .035)), 1));
        Cv2.MorphologyEx(mask, mask, MorphTypes.Close, progressBridge);
        if (glorp)
        {
            using var outlineBridge = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(3, 3));
            Cv2.MorphologyEx(mask, mask, MorphTypes.Close, outlineBridge);
        }
        Cv2.FindContours(mask, out Point[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        double wideLeft = crop.Width / 2.0 - viewportHeight * .274;
        double compactLeft = crop.Width / 2.0 - viewportHeight * .182;
        foreach (var contour in contours)
        {
            var box = Cv2.BoundingRect(contour);
            var rotated = Cv2.MinAreaRect(contour);
            double solidity = Math.Max(
                Cv2.ContourArea(contour) / Math.Max(1, (box.Width - 1) * (box.Height - 1)),
                Cv2.ContourArea(contour) / Math.Max(1, rotated.Size.Width * rotated.Size.Height));
            double meterThickness = Math.Min(box.Height, Math.Min(rotated.Size.Width, rotated.Size.Height) + 1);
            // Recorded reels use both wide and compact progress layouts, anchored at viewport center.
            if (Math.Min(Math.Abs(box.Left - wideLeft), Math.Abs(box.Left - compactLeft)) <= viewportHeight * .018
                && box.Width >= viewportHeight * .02 && box.Width <= viewportHeight * (glorp ? .565 : .56)
                && meterThickness >= viewportHeight * .006 && meterThickness <= viewportHeight * .018
                // Contour coordinates cover (w-1)*(h-1); using pixel-box area
                // unfairly rejects the same thin rectangle at smaller resolutions.
                && solidity >= .8)
                return box;
        }
        return !fillOnly ? FindReelProgress(crop, offsetY, viewportHeight, glorp, true, minValue) : null;
    }

    private static Rect? DetectInlineReelFish(Mat crop, int offsetY, double height)
    {
        int top = Math.Max(0, (int)(height * .79) - offsetY);
        int bottom = Math.Min(crop.Height, (int)(height * .90) - offsetY);
        if (bottom <= top) return null;
        using var strip = new Mat(crop, new Rect(0, top, crop.Width, bottom - top));
        using var hsv = new Mat(); using var mask = new Mat();
        Cv2.CvtColor(strip, hsv, ColorConversionCodes.BGR2HSV);
        // Bright foreground silhouette, independent of hue.
        Cv2.InRange(hsv, new Scalar(0, 60, 235), new Scalar(179, 255, 255), mask);
        Cv2.FindContours(mask, out Point[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        Rect? candidate = null;
        foreach (var contour in contours)
        {
            var box = Cv2.BoundingRect(contour);
            double centerY = offsetY + top + box.Y + box.Height / 2.0;
            double solidity = Cv2.ContourArea(contour) / Math.Max(1, box.Width * box.Height);
            if (box.Width < height * .022 || box.Width > height * .04
                || box.Height < height * .075 || box.Height > height * .09
                || centerY < height * .835 || centerY > height * .85
                || solidity < .55 || solidity > .8
                || Math.Abs(box.X + box.Width / 2.0 - crop.Width / 2.0) > height * .5) continue;
            if (candidate.HasValue) return null;
            candidate = new Rect(box.X, top + box.Y, box.Width, box.Height);
        }
        if (!candidate.HasValue)
        {
            using var vBridge = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(3, Math.Max(3, (int)Math.Round(height * .022))));
            Cv2.MorphologyEx(mask, mask, MorphTypes.Close, vBridge);
            Cv2.FindContours(mask, out contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
            foreach (var contour in contours)
            {
                var box = Cv2.BoundingRect(contour);
                double centerY = offsetY + top + box.Y + box.Height / 2.0;
                double solidity = Cv2.ContourArea(contour) / Math.Max(1, box.Width * box.Height);
                if (box.Width < height * .022 || box.Width > height * .04
                    || box.Height < height * .075 || box.Height > height * .09
                    || centerY < height * .835 || centerY > height * .85
                    || solidity < .55 || solidity > .8
                    || Math.Abs(box.X + box.Width / 2.0 - crop.Width / 2.0) > height * .5) continue;
                if (candidate.HasValue) return null;
                candidate = new Rect(box.X, top + box.Y, box.Width, box.Height);
            }
        }
        return candidate;
    }

    private static bool DetectStructuralReelMeter(Mat crop, int offsetY, double height)
    {
        int top = Math.Max(0, (int)(height * .905) - offsetY);
        int bottom = Math.Min(crop.Height, (int)(height * .938) - offsetY);
        if (bottom <= top) return false;
        using var strip = new Mat(crop, new Rect(0, top, crop.Width, bottom - top));
        using var normalized = new Mat();
        Cv2.Resize(strip, normalized, new Size((int)Math.Round(strip.Width * 1080 / height),
            (int)Math.Round(strip.Height * 1080 / height)), 0, 0, InterpolationFlags.Area);
        height = 1080;
        int halfWidth = Math.Min(normalized.Width / 2, (int)(height * .24));
        if (halfWidth == 0) return false;
        using var center = new Mat(normalized, new Rect(normalized.Width / 2 - halfWidth, 0, halfWidth * 2, normalized.Height));
        using var hsv = new Mat(); using var value = new Mat(); using var edges = new Mat();
        Cv2.CvtColor(center, hsv, ColorConversionCodes.BGR2HSV);
        Cv2.ExtractChannel(hsv, value, 2);
        Cv2.GaussianBlur(value, value, new Size(3, 3), .7);
        Cv2.Canny(value, edges, 20, 50);
        // Hough's gap allowance can join rows of idle rod-stat lettering into
        // paired "meter" edges. Require real horizontal edge runs before
        // bridging short occlusions in a progress meter.
        // Allow one pixel of vertical rasterization/tilt without joining gaps
        // horizontally between separate letters.
        using var verticalTolerance = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(1, 3));
        Cv2.Dilate(edges, edges, verticalTolerance);
        using var horizontal = Cv2.GetStructuringElement(MorphShapes.Rect, new Size((int)(height * .06), 1));
        Cv2.MorphologyEx(edges, edges, MorphTypes.Open, horizontal);
        var lines = Cv2.HoughLinesP(edges, 1, Math.PI / 180, (int)(height * .09), height * .16, height * .04)
            .Where(line => Math.Abs(line.P1.Y - line.P2.Y) <= height * .002).ToArray();
        foreach (var a in lines)
        foreach (var b in lines)
        {
            double separation = Math.Abs((a.P1.Y + a.P2.Y - b.P1.Y - b.P2.Y) / 2.0);
            int left = Math.Max(Math.Min(a.P1.X, a.P2.X), Math.Min(b.P1.X, b.P2.X));
            int right = Math.Min(Math.Max(a.P1.X, a.P2.X), Math.Max(b.P1.X, b.P2.X));
            if (separation >= height * .009 && separation <= height * .018
                && right - left >= height * .16)
                return true;
        }
        return false;
    }

    private static bool DetectColoredReelMeter(Mat crop, int offsetY, double height)
    {
        int top = Math.Max(0, (int)(height * .90) - offsetY);
        int bottom = Math.Min(crop.Height, (int)(height * .94) - offsetY);
        if (bottom <= top) return false;
        using var strip = new Mat(crop, new Rect(0, top, crop.Width, bottom - top));
        using var hsv = new Mat(); using var mask = new Mat(); using var wrapped = new Mat();
        Cv2.CvtColor(strip, hsv, ColorConversionCodes.BGR2HSV);
        // Every hue band below requires these saturation/value bounds. Empty
        // support cannot contain a colored meter, so avoid all band searches.
        Cv2.InRange(hsv, new Scalar(0, 60, 20), new Scalar(179, 255, 255), mask);
        if (Cv2.CountNonZero(mask) == 0) return false;
        using var corridor = Cv2.GetStructuringElement(MorphShapes.Rect,
            new Size(Math.Max(3, (int)(height * .06)), Math.Max(2, (int)(height * .003))));
        // A dim colored meter may have the same value as the scenery behind
        // it. Separate hue bands instead of requiring a luminance edge there.
        for (int hue = 0; hue < 180; hue += 12)
        for (int saturation = 60; saturation <= 180; saturation += 60)
        {
            Cv2.InRange(hsv, new Scalar(Math.Max(0, hue - 8), saturation, 20), new Scalar(Math.Min(179, hue + 8), 255, 255), mask);
            if (hue == 0)
            {
                Cv2.InRange(hsv, new Scalar(172, saturation, 20), new Scalar(179, 255, 255), wrapped);
                Cv2.BitwiseOr(mask, wrapped, mask);
            }
            // Remove thin ornaments joining the meter to the scenery without
            // bridging any missing horizontal part of the meter itself.
            Cv2.MorphologyEx(mask, mask, MorphTypes.Open, corridor);
            Cv2.FindContours(mask, out Point[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
            foreach (var contour in contours)
            {
                var box = Cv2.BoundingRect(contour);
                // Require the complete centered, thin, solid meter corridor.
                // Separate letters or a short fill cannot establish this box.
                if (box.Width < height * .52 || box.Width > height * .57
                    || box.Height < height * .006 || box.Height > height * .018
                    || Math.Abs(box.X + box.Width / 2.0 - crop.Width / 2.0) > height * .012
                    || box.Top == 0 || box.Bottom >= strip.Height) continue;
                // Ignore the anti-aliased perimeter, then require current
                // color support across the full length of the interior.
                int inset = Math.Min(box.Height / 4, Math.Max(1, (int)(height * .0015)));
                using var interior = new Mat(mask, new Rect(box.X + inset, box.Y + inset,
                    box.Width - 2 * inset, box.Height - 2 * inset));
                if (Cv2.CountNonZero(interior) < interior.Total() * .90) continue;
                return true;
            }
        }
        return false;
    }

    // Sample the fill from the current image. A solid body survives the arrow,
    // needle and slash effects as a rectangle of the same color on both sides.
    private static Rect? DetectSolidReelBar(Mat track, int offsetY, double height)
    {
        int center = (int)Math.Round(height * .853) - offsetY;
        int radius = (int)Math.Round(height * .045);
        if (radius < 2 || center - radius < 0 || center + radius >= track.Height) return null;
        using var band = new Mat(track, new Rect(0, center - radius, track.Width, 2 * radius));
        var counts = new Dictionary<Vec3b, int>();
        int step = Math.Max(1, (int)(height * .008));
        int width = band.Width;
        for (int x = 0; x < width; x += step)
        {
            var color = band.At<Vec3b>(radius, x);
            if (Math.Max(color.Item0, Math.Max(color.Item1, color.Item2)) < 64) continue;
            counts[color] = counts.GetValueOrDefault(color) + 1;
        }
        using var mask = new Mat();
        using var bridge = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(2 * (int)(height * .022) + 1, 1));
        Rect? body = null;
        foreach (var (color, count) in counts)
        {
            if (count * step < height * .06) continue;
            Cv2.InRange(band, new Scalar(color.Item0 - 8, color.Item1 - 8, color.Item2 - 8),
                new Scalar(color.Item0 + 8, color.Item1 + 8, color.Item2 + 8), mask);
            Cv2.MorphologyEx(mask, mask, MorphTypes.Close, bridge);
            Cv2.FindContours(mask, out Point[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
            foreach (var contour in contours)
            {
                var box = Cv2.BoundingRect(contour);
                if (box.Width < height * .10 || box.Width > height * .90 ||
                    box.Height < height * .046 || box.Height > height * .062 ||
                    Math.Abs(box.Y + box.Height / 2.0 - radius) > height * .008 ||
                    box.Left == 0 || box.Right == band.Width ||
                    Cv2.ContourArea(contour) < .90 * box.Width * box.Height) continue;
                var candidate = new Rect(box.X, center - radius + box.Y, box.Width, box.Height);
                if (body.HasValue && body.Value != candidate) return null;
                body = candidate;
            }
        }
        return body;
    }

    private static Rect? DetectInlineReelBar(Mat track, int offsetY, double height)
    {
        int top = Math.Max(0, (int)(height * .81) - offsetY);
        int bottom = Math.Min(track.Height, (int)(height * .90) - offsetY);
        if (bottom <= top) return null;
        using var strip = new Mat(track, new Rect(0, top, track.Width, bottom - top));
        using var hsv = new Mat(); using var mask = new Mat();
        Cv2.CvtColor(strip, hsv, ColorConversionCodes.BGR2HSV);
        using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect,
            new Size(Math.Max(3, (int)(height * .05)), Math.Max(3, (int)(height * .005))));
        var candidates = new List<Rect>();
        // Sweep brightness levels, keeping only solid control-sized rectangles.
        // Opening removes narrow glyphs and effects connected to their edges.
        for (int value = 64; value <= 224; value += 32)
        {
            Cv2.InRange(hsv, new Scalar(0, 0, value), new Scalar(179, 255, 255), mask);
            Cv2.MorphologyEx(mask, mask, MorphTypes.Open, kernel);
            Cv2.FindContours(mask, out Point[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
            foreach (var contour in contours)
            {
                var box = Cv2.BoundingRect(contour);
                if (box.Width < height * .10 || box.Width > height * .8
                    || box.Height < height * .046 || box.Height > height * .062
                    || box.Top == 0 || box.Bottom >= strip.Height
                    || Math.Abs(offsetY + top + box.Y + box.Height / 2.0 - height * .853) > height * .008
                    || Cv2.ContourArea(contour) / Math.Max(1, box.Width * box.Height) < .94) continue;
                candidates.Add(new Rect(box.X, top + box.Y, box.Width, box.Height));
            }
        }
        if (candidates.Count == 0) return null;
        var best = candidates.OrderByDescending(box => box.Width).First();
        return candidates.Any(box => Math.Abs(box.Left - best.Left) > height * .02
            || Math.Abs(box.Right - best.Right) > height * .02) ? null : best;
    }

    private static Rect? DetectGeometricReelBar(Mat track, int offsetY, double height)
    {
        int top = Math.Max(0, (int)(height * .81) - offsetY);
        int bottom = Math.Min(track.Height, (int)(height * .90) - offsetY);
        if (bottom <= top) return null;
        using var band = new Mat(track, new Rect(0, top, track.Width, bottom - top));
        using var hsv = new Mat(); using var value = new Mat(); using var edges = new Mat();
        Cv2.CvtColor(band, hsv, ColorConversionCodes.BGR2HSV);
        Cv2.ExtractChannel(hsv, value, 2);
        Cv2.GaussianBlur(value, value, new Size(5, 5), 1);
        Cv2.Canny(value, edges, 20, 50);
        var lines = Cv2.HoughLinesP(edges, 1, Math.PI / 180, Math.Max(15, (int)(height * .05)),
            height * .10, height * .025)
            .Select(line => line.P1.X <= line.P2.X ? line : new LineSegmentPoint(line.P2, line.P1))
            .Where(line => Math.Abs(line.P2.Y - line.P1.Y) <= (line.P2.X - line.P1.X) * .08).ToArray();
        var candidates = new List<Rect>();
        for (int i = 0; i < lines.Length; i++)
        for (int j = i + 1; j < lines.Length; j++)
        {
            var a = lines[i]; var b = lines[j];
            double separation = Math.Abs((a.P1.Y + a.P2.Y - b.P1.Y - b.P2.Y) / 2.0);
            // The moving control is taller than the stationary track. Require
            // matching top/bottom extents, not merely any two horizontal edges.
            if (separation < height * .046 || separation > height * .062
                || Math.Abs(a.P1.X - b.P1.X) > height * .018
                || Math.Abs(a.P2.X - b.P2.X) > height * .018) continue;
            int left = (a.P1.X + b.P1.X) / 2, right = (a.P2.X + b.P2.X) / 2;
            int y = Math.Min(Math.Min(a.P1.Y, a.P2.Y), Math.Min(b.P1.Y, b.P2.Y));
            int trackMargin = Math.Max(0, track.Width / 2 - (int)(height * .51));
            if (left < trackMargin || right > track.Width - trackMargin || right - left > height * .8) continue;
            bool HasSide(int x)
            {
                int radius = Math.Max(2, (int)(height * .006));
                int x1 = Math.Max(0, x - radius), x2 = Math.Min(edges.Width, x + radius + 1);
                int y2 = Math.Min(edges.Height, y + (int)Math.Round(separation));
                using var side = new Mat(edges, new Rect(x1, y, x2 - x1, y2 - y));
                using var rows = new Mat();
                Cv2.Reduce(side, rows, ReduceDimension.Column, ReduceTypes.Max, MatType.CV_8U);
                return Cv2.CountNonZero(rows) >= side.Height * .65;
            }
            if (!HasSide(left) || !HasSide(right)) continue;
            candidates.Add(new Rect(left, top + y, right - left + 1, (int)Math.Round(separation)));
        }
        if (candidates.Count == 0) return null;
        var best = candidates.OrderByDescending(box => box.Width).First();
        if (candidates.Any(box => Math.Abs(box.Left - best.Left) > height * .025
            || Math.Abs(box.Right - best.Right) > height * .025)) return null;
        return best;
    }

    private static Rect? DetectDimReelBar(Mat track, int offsetY, double viewportHeight, bool cyan = false)
    {
        using var hsv = new Mat();
        using var mask = new Mat();
        Cv2.CvtColor(track, hsv, ColorConversionCodes.BGR2HSV);
        if (cyan)
            Cv2.InRange(hsv, new Scalar(90, 80, 130), new Scalar(110, 190, 255), mask);
        else
            Cv2.InRange(hsv, new Scalar(0, 35, 40), new Scalar(35, 160, 160), mask);
        int kernelSize = Math.Max(3, (int)Math.Round(viewportHeight * .0035));
        using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(kernelSize, kernelSize));
        Cv2.MorphologyEx(mask, mask, MorphTypes.Open, kernel);
        if (cyan)
        {
            // Bridge the narrow fish needle through the colored control bar.
            using var bridge = Cv2.GetStructuringElement(MorphShapes.Rect,
                new Size(Math.Max(3, (int)Math.Round(viewportHeight * .032)), kernelSize));
            Cv2.MorphologyEx(mask, mask, MorphTypes.Close, bridge);
        }
        Cv2.FindContours(mask, out Point[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        Rect? candidate = null;
        foreach (var contour in contours)
        {
            var box = Cv2.BoundingRect(contour);
            if (cyan && (box.Left <= 0 || box.Top <= 0 || box.Right >= track.Width || box.Bottom >= track.Height))
                continue;
            double centerY = offsetY + box.Y + box.Height / 2.0;
            if (box.Width < viewportHeight * .03 || box.Width > viewportHeight * .9
                || box.Height < viewportHeight * .028 || box.Height > viewportHeight * .075
                || centerY < viewportHeight * .78 || centerY > viewportHeight * .90
                || Cv2.ContourArea(contour) / (box.Width * box.Height) < .8) continue;
            // Ambiguous geometry must not become a control target.
            if (candidate.HasValue) return null;
            candidate = box;
        }
        return candidate;
    }

    private static Rect? FindTrackBar(Mat hsv, int absOffsetY, double scaleFactor, MinigameTheme theme)
    {
        int cropW = hsv.Width;
        int cropH = hsv.Height;
        using var barMask = new Mat();
        MaskBar(hsv, barMask, theme);
        // Morphological CLOSE with horizontal structuring element:
        // Bridges the vertical fish needle cutting through the catch bar, merging it into one complete bar
        int closeKernelW = (int)Math.Max(25, Math.Round(35 * scaleFactor));
        int closeKernelH = (int)Math.Max(3, Math.Round(5 * scaleFactor));
        using var closeKernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(closeKernelW, closeKernelH));
        using var bridgedBarMask = new Mat();
        Cv2.MorphologyEx(barMask, bridgedBarMask, MorphTypes.Close, closeKernel);

        // 2. Find Catch Bar Contours
        Cv2.FindContours(bridgedBarMask, out Point[][] contours, out HierarchyIndex[] _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);

        Rect? bestBar = null;
        double maxArea = 0;
        int minBarH = (int)Math.Max(20, Math.Round(26 * scaleFactor));
        int maxBarH = (int)Math.Max(120, Math.Round(140 * scaleFactor));
        int minBarW = (int)Math.Max(30, Math.Round(55 * scaleFactor));
        int maxBarW = (int)(cropW * 0.95);

        foreach (var cnt in contours)
        {
            Rect rect = Cv2.BoundingRect(cnt);
            // The center-anchored reel fits inside this ROI even at its extremes.
            // A clipped shape cannot establish a complete control bar: bright
            // scenery at the capture edge otherwise keeps re-entering Reeling.
            if (rect.Left <= 0 || rect.Top <= 0 || rect.Right >= cropW)
                continue;
            if (theme == MinigameTheme.Ruinous &&
                (rect.Height < scaleFactor * 1080 * .046 || rect.Height > scaleFactor * 1080 * .062
                || Math.Abs(absOffsetY + rect.Y + rect.Height / 2.0 - scaleFactor * 1080 * .853) > scaleFactor * 1080 * .01))
                continue;
            // Color alone cannot turn a companion effect above the track into
            // a control bar. These ordinary colored themes share its UI band.
            if (theme is MinigameTheme.Feline or MinigameTheme.Trident or MinigameTheme.Golden
                && Math.Abs(absOffsetY + rect.Y + rect.Height / 2.0 - scaleFactor * 1080 * .853) > scaleFactor * 1080 * .035)
                continue;

            // An announcement line ("Today has 1.3x luck for ...") closes into a white
            // block too, but it is flatter than any bar and sits just above the track.
            double middle = (absOffsetY + rect.Y + rect.Height / 2.0) / (scaleFactor * 1080);
            if (theme == MinigameTheme.Default && rect.Height < scaleFactor * 1080 * .04 && middle is > .77 and < .833)
                continue;

            RotatedRect minRect = Cv2.MinAreaRect(cnt);
            double rotW = Math.Max(minRect.Size.Width, minRect.Size.Height);
            double rotH = Math.Min(minRect.Size.Width, minRect.Size.Height);
            double rotArea = rotW * rotH;
            double bboxArea = rect.Width * rect.Height;
            double cntArea = Cv2.ContourArea(cnt);
            double aaSolidity = bboxArea > 0 ? (cntArea / bboxArea) : 0;
            double rotSolidity = rotArea > 0 ? (cntArea / rotArea) : 0;
            double effectiveSolidity = Math.Max(aaSolidity, rotSolidity);

            // If clipped at the bottom of the track slice, reject only if neither axis-aligned
            // nor rotated geometry can establish a bounded control bar (e.g. extending scenery).
            if (rect.Bottom >= cropH && rect.Height > maxBarH && rotH > maxBarH)
                continue;

            // Height and width bounds isolate minigame bar (supporting tilted bars from screen shake)
            bool sizeMatches = (rect.Height >= minBarH && rect.Height <= maxBarH && rect.Width >= minBarW && rect.Width <= maxBarW)
                            || (rotH >= minBarH && rotH <= maxBarH && rotW >= minBarW && rotW <= maxBarW);

            if (sizeMatches)
            {
                // Solid rectangular catch bar has solidity >= 0.70 (or rotated solidity >= 0.60 when tilted during screen shake).
                // Floating text notifications (e.g. catch banner) and splashes have solidity < 0.55.
                if (effectiveSolidity < 0.60)
                    continue;

                if (bboxArea > maxArea)
                {
                    maxArea = bboxArea;
                    bestBar = rect;
                }
            }
        }

        return bestBar;
    }

    private DetectionResult ProcessTrackCore(Mat crop, Mat hsv, int absOffsetX, int absOffsetY,
        double scaleFactor, MinigameTheme theme, bool generateDebug, Rect? verifiedBar = null, bool requireBarAndFish = false)
    {
        var result = new DetectionResult();
        try
        {
        int cropH = crop.Height;
        int cropW = crop.Width;
        if (hsv.Empty()) Cv2.CvtColor(crop, hsv, ColorConversionCodes.BGR2HSV);
        Rect? bestBar = verifiedBar ?? FindTrackBar(hsv, absOffsetY, scaleFactor, theme);
        if (requireBarAndFish && !bestBar.HasValue) return result;
        Rect localBar = default;
        if (bestBar.HasValue)
        {
            localBar = bestBar.Value;
            result.BarFound = true;
            result.BarLeft = absOffsetX + localBar.Left;
            result.BarRight = absOffsetX + localBar.Right;
            result.BarCenter = (result.BarLeft + result.BarRight) / 2.0;
            result.BarWidth = localBar.Width;
        }

        // 3. Fish Needle Search:
        result.ResolvedTheme = theme;
        // Needle has Slate Blue silhouette (B channel dominant over R and G, ~70-88px tall)
        int minNeedleHeight = (int)Math.Max(15, Math.Round(25 * scaleFactor));

        int searchY1 = bestBar.HasValue 
            ? Math.Max(0, localBar.Top - (int)Math.Round(15 * scaleFactor)) 
            : (int)(cropH * 0.35);
        int searchY2 = bestBar.HasValue 
            ? Math.Min(cropH, localBar.Bottom + (int)Math.Round(15 * scaleFactor)) 
            : (int)(cropH * 0.95);

        // Constrain needle search to the physical minigame track zone
        // Excludes outer screen margins, borders, and distant ocean water
        int trackSearchX1 = bestBar.HasValue 
            ? Math.Max(25, localBar.Left - (int)(localBar.Width * 1.7)) 
            : (int)Math.Max(45, Math.Round(50 * scaleFactor));
        int trackSearchX2 = bestBar.HasValue 
            ? Math.Min(cropW - 25, localBar.Right + (int)(localBar.Width * 1.7)) 
            : cropW - (int)Math.Max(45, Math.Round(50 * scaleFactor));

        // The reel's end arrows and outline are outside the needle travel area.
        // They otherwise beat an occluded marker during Ruinous Oath's slash.
        int travelRadius = (int)Math.Round(scaleFactor * 1080 * .49);
        trackSearchX1 = Math.Max(trackSearchX1, cropW / 2 - travelRadius);
        trackSearchX2 = Math.Min(trackSearchX2, cropW / 2 + travelRadius);

        int[] colHist = new int[cropW];

        int searchW = trackSearchX2 - trackSearchX1 + 1;
        int searchH = searchY2 - searchY1;
        if (searchW > 0 && searchH > 0 && trackSearchX1 >= 0 && trackSearchX1 + searchW <= cropW && searchY1 >= 0 && searchY1 + searchH <= cropH)
        {
            Rect needleSearchRoi = new Rect(trackSearchX1, searchY1, searchW, searchH);
            using var needleMask = new Mat();
            using var needleHsv = new Mat(hsv, needleSearchRoi);
            if (theme == MinigameTheme.Feline || theme == MinigameTheme.Golden)
                Cv2.InRange(needleHsv, new Scalar(0, 0, 200), new Scalar(179, 55, 255), needleMask);
            else if (theme == MinigameTheme.Trident)
                Cv2.InRange(needleHsv, new Scalar(0, 0, 0), new Scalar(179, 255, 50), needleMask);
            else
                Cv2.InRange(needleHsv, new Scalar(100, 25, 70), new Scalar(125, 115, 125), needleMask);
            // Native OpenCV SIMD column reduction: sums matching pixels per column
            using var colScores = new Mat();
            Cv2.Reduce(needleMask, colScores, ReduceDimension.Row, ReduceTypes.Sum, MatType.CV_32S);

            System.Runtime.InteropServices.Marshal.Copy(colScores.Data, colHist, trackSearchX1, searchW);
            for (int x = trackSearchX1; x <= trackSearchX2; x++)
                colHist[x] /= 255;
        }

        // Peak Prominence & Narrow Width Isolation:
        // A true fish needle in Fisch is a sharp vertical silhouette (8px to 25px wide).
        // Background ocean water and dock planks form wide, continuous fields (>40px wide).
        // By evaluating peak prominence relative to baseline shoulders (scaled with scaleFactor) and contiguity,
        // we completely eliminate false detections on ocean water across all resolutions.
        int bestNeedleX = -1;
        double bestNeedleScore = 0;

        int shoulderDist = Math.Max(15, (int)Math.Round(25 * scaleFactor));
        int maxNeedleWidth = Math.Max(20, (int)Math.Round(32 * scaleFactor));
        int edgeMargin = Math.Max(shoulderDist, (int)Math.Round(18 * scaleFactor));

        for (int nx = trackSearchX1 + edgeMargin; nx <= trackSearchX2 - edgeMargin; nx++)
        {
            if (colHist[nx] >= minNeedleHeight)
            {
                int leftIdx = Math.Clamp(nx - shoulderDist, trackSearchX1, trackSearchX2);
                int rightIdx = Math.Clamp(nx + shoulderDist, trackSearchX1, trackSearchX2);
                int baseline = Math.Max(colHist[leftIdx], colHist[rightIdx]);
                int prominence = colHist[nx] - baseline;

                // Evaluate contiguous peak width at half-prominence above baseline (FWHM):
                // Background ocean water typically creates an elevated noise floor (~20-30px).
                // Measuring width at half-prominence accurately detects sharp needles even across illuminated/noisy water.
                int halfHeightThresh = baseline + Math.Max(4, prominence / 2);
                int leftEdge = nx;
                while (leftEdge > trackSearchX1 && nx - leftEdge <= maxNeedleWidth && colHist[leftEdge] >= halfHeightThresh) leftEdge--;
                int rightEdge = nx;
                while (rightEdge < trackSearchX2 && rightEdge - nx <= maxNeedleWidth && colHist[rightEdge] >= halfHeightThresh) rightEdge++;
                int peakWidth = rightEdge - leftEdge - 1;

                // Needle must be narrow (<= maxNeedleWidth) and have significant localized prominence
                if (peakWidth <= maxNeedleWidth && prominence >= Math.Max(10, (int)(minNeedleHeight * 0.35)))
                {
                    double score = (prominence * 1.6) + colHist[nx];
                    if (score > bestNeedleScore)
                    {
                        bestNeedleScore = score;
                        bestNeedleX = nx;
                    }
                }
            }
        }

        // Fallback: If no prominent peak was found (e.g. low-contrast lighting), check highest narrow cluster
        if (bestNeedleX < 0)
        {
            int fallbackMax = 0;
            for (int nx = trackSearchX1 + edgeMargin; nx <= trackSearchX2 - edgeMargin; nx++)
            {
                if (colHist[nx] > fallbackMax && colHist[nx] >= minNeedleHeight)
                {
                    int fallbackThresh = Math.Max(minNeedleHeight / 2, (int)(colHist[nx] * 0.65));
                    int leftScan = nx; while (leftScan > trackSearchX1 && nx - leftScan <= maxNeedleWidth && colHist[leftScan] >= fallbackThresh) leftScan--;
                    int rightScan = nx; while (rightScan < trackSearchX2 && rightScan - nx <= maxNeedleWidth && colHist[rightScan] >= fallbackThresh) rightScan++;
                    if ((rightScan - leftScan - 1) <= maxNeedleWidth)
                    {
                        fallbackMax = colHist[nx];
                        bestNeedleX = nx;
                    }
                }
            }
        }

        if (bestNeedleX >= 0)
        {
            // Sub-pixel centroid around the peak needle column (scaled radius window)
            int winRadius = Math.Max(4, (int)Math.Round(6 * scaleFactor));
            int winStart = Math.Max(0, bestNeedleX - winRadius);
            int winEnd = Math.Min(cropW - 1, bestNeedleX + winRadius);
            long weightedSum = 0;
            int totalWeight = 0;

            int localBase = Math.Min(colHist[winStart], colHist[winEnd]);
            for (int wx = winStart; wx <= winEnd; wx++)
            {
                int w = colHist[wx];
                if (w > localBase)
                {
                    int netW = w - localBase;
                    weightedSum += (long)wx * netW;
                    totalWeight += netW;
                }
            }

            double subpixelX = totalWeight > 0 ? (double)weightedSum / totalWeight : bestNeedleX;
            result.FishFound = true;
            result.FishX = absOffsetX + (int)Math.Round(subpixelX);
        }

        // 4. Annotated Debug Frame (for live preview and flight recorder)
        if (generateDebug && (!requireBarAndFish || result.FishFound))
        {
            Mat debug = crop.Clone();

            if (result.BarFound)
            {
                // Green box over catch bar
                Cv2.Rectangle(debug, localBar, Scalar.FromRgb(0, 230, 118), 2);

                // Orange line at bar center
                int localCenter = (int)((localBar.Left + localBar.Right) / 2.0);
                Cv2.Line(debug, new Point(localCenter, 0), new Point(localCenter, cropH), Scalar.FromRgb(255, 152, 0), 2);
            }

            if (result.FishFound)
            {
                // Cyan vertical line on fish needle
                int localFishX = result.FishX - absOffsetX;
                if (localFishX >= 0 && localFishX < cropW)
                {
                    Cv2.Line(debug, new Point(localFishX, 0), new Point(localFishX, cropH), Scalar.FromRgb(0, 229, 255), 2);
                    Cv2.Circle(debug, new Point(localFishX, cropH / 2), 4, Scalar.FromRgb(0, 229, 255), -1);
                }
            }

            result.AnnotatedFrame = debug;
        }



            return result;
        }
        catch
        {
            return result;
        }
    }

    private static Mat? _shakeTemplateMat;
    private static readonly object _templateLock = new();

    private static Mat? GetShakeTemplate()
    {
        if (_shakeTemplateMat == null || _shakeTemplateMat.IsDisposed)
        {
            lock (_templateLock)
            {
                if (_shakeTemplateMat == null || _shakeTemplateMat.IsDisposed)
                {
                    try
                    {
                        string basePath = AppDomain.CurrentDomain.BaseDirectory;
                        string[] candidatePaths = {
                            System.IO.Path.Combine(basePath, "Assets", "shake_template.png"),
                            System.IO.Path.Combine(basePath, "shake_template.png")
                        };

                        foreach (var path in candidatePaths)
                        {
                            if (System.IO.File.Exists(path))
                            {
                                var loaded = Cv2.ImRead(path, ImreadModes.Color);
                                if (loaded != null && !loaded.Empty())
                                {
                                    _shakeTemplateMat = loaded;
                                    break;
                                }
                            }
                        }

                        if (_shakeTemplateMat == null || _shakeTemplateMat.Empty())
                        {
                            var asm = System.Reflection.Assembly.GetExecutingAssembly();
                            using var stream = asm.GetManifestResourceStream("FischMacroCS.Assets.shake_template.png");
                            if (stream != null)
                            {
                                using var ms = new System.IO.MemoryStream();
                                stream.CopyTo(ms);
                                _shakeTemplateMat = Cv2.ImDecode(ms.ToArray(), ImreadModes.Color);
                            }
                        }
                    }
                    catch { }
                }
            }
        }
        return _shakeTemplateMat;
    }

    internal static IEnumerable<int> TileOrigins(int extent, int tileSize, int overlap)
    {
        int last = extent - tileSize;
        int step = Math.Max(1, tileSize - overlap);
        for (int start = 0; start < last; start += step)
            yield return start;
        yield return last;
    }

    private readonly ShakeTextSearch _shakeSearch = new();

    /// <param name="incremental">For a loop over live frames: spread the slower methods over successive calls.</param>
    public ShakeDetectionResult DetectShakeIcon(Mat crop, int absOffsetX, int absOffsetY, double scaleFactor = 1.0, bool generateDebug = true,
        Func<bool>? shouldInterrupt = null, bool incremental = false)
    {
        var result = new ShakeDetectionResult();
        if (crop == null || crop.Empty()) return result;
        bool Interrupted()
        {
            if (result.Interrupted) return true;
            if (shouldInterrupt?.Invoke() != true) return false;
            result.Interrupted = true;
            return true;
        }

        int cropW = crop.Width;
        int cropH = crop.Height;

        try
        {
            Rect? bestRect = null;
            double bestConfidence = 0;

            // The button may overlap the avatar, hotbar or top controls. Match its
            // text across the viewport rather than excluding whole screen bands.
            int searchX1 = 0, searchY1 = 0, searchW = cropW, searchH = cropH;
            Mat? template = GetShakeTemplate();
            if (template != null && !template.Empty())
            {
                var hit = incremental
                    ? _shakeSearch.FindNext(crop, template, Interrupted)
                    : new ShakeTextSearch().FindInFrame(crop, template, Interrupted);
                if (result.Interrupted) return result;
                bestRect = hit?.Bounds;
                bestConfidence = hit?.Confidence ?? 0;
            }
            if (bestRect.HasValue)
            {
                result.Found = true;
                result.Center = new Point(absOffsetX + bestRect.Value.X + bestRect.Value.Width / 2,
                    absOffsetY + bestRect.Value.Y + bestRect.Value.Height / 2);
                result.BoundingBox = bestRect.Value;
                result.ContrastScore = bestConfidence;
            }

            if (generateDebug)
            {
                Mat debug = crop.Clone();

                // Draw subtle active search zone frame
                Cv2.Rectangle(debug, new Rect(searchX1, searchY1, searchW, searchH), Scalar.FromRgb(30, 41, 59), 1);

                if (result.Found && bestRect.HasValue)
                {
                    int localCx = result.Center.X - absOffsetX;
                    int localCy = result.Center.Y - absOffsetY;
                    int radius = Math.Max(bestRect.Value.Width, bestRect.Value.Height);

                    // Draw neon emerald targeting circle around the shake button
                    Cv2.Circle(debug, new Point(localCx, localCy), radius / 2 + 10, Scalar.FromRgb(0, 230, 118), 2);

                    // Draw neon targeting box on the text glyphs
                    Cv2.Rectangle(debug, bestRect.Value, Scalar.FromRgb(0, 255, 128), 1);

                    // Draw golden crosshair at center of button
                    Cv2.DrawMarker(debug, new Point(localCx, localCy), Scalar.FromRgb(255, 215, 0), MarkerTypes.Cross, 22, 2);

                    // Draw label
                    int badgeY = Math.Max(20, bestRect.Value.Y - 8);
                    Cv2.PutText(debug, $"SHAKE [{result.Center.X}, {result.Center.Y}] ({result.ContrastScore * 100:F0}%)",
                        new Point(Math.Max(4, bestRect.Value.X - 10), badgeY),
                        HersheyFonts.HersheySimplex, 0.45, Scalar.FromRgb(0, 255, 128), 1);
                }
                else
                {
                    Cv2.PutText(debug, "WATCHING FOR SHAKE BUTTON...", new Point(14, 24),
                        HersheyFonts.HersheySimplex, 0.42, Scalar.FromRgb(148, 163, 184), 1);
                }
                result.AnnotatedFrame = debug;
            }

            return result;
        }
        catch (GameplayInterruptedException) { throw; }
        catch (FishingSafetyException) { throw; }
        catch (OperationCanceledException) { throw; }
        catch
        {
            return result;
        }
    }

    public Point? FindShakeTarget(Mat crop, int absOffsetX, int absOffsetY, double scaleFactor = 1.0)
    {
        var res = DetectShakeIcon(crop, absOffsetX, absOffsetY, scaleFactor, false);
        return res.Found ? res.Center : null;
    }

    /// <summary>
    /// Detects the Fisch casting power bar in real time.
    /// Locates the green target peak line and the rising white power fill.
    /// Computes accurate [0..100%] fill percentage for closed-loop perfect cast release.
    /// </summary>
    public CastBarResult DetectCastBar(Mat frame, MinigameTheme theme = MinigameTheme.Default, bool generateDebug = true)
    {
        var res = new CastBarResult();
        if (frame == null || frame.Empty()) return res;

        int frameW = frame.Width;
        int frameH = frame.Height;
        if (frameW < 50 || frameH < 50) return res;

        try
        {
            // Center-anchored height-scaled ROI for avatar's overhead cast bar (aspect-ratio invariant for 16:9, 16:10, 21:9, 32:9)
            int roiHalfW = (int)Math.Round(frameH * 0.28);
            int roiX = Math.Max(0, (frameW / 2) - roiHalfW);
            int roiW = Math.Min(frameW - roiX, roiHalfW * 2);
            int roiY = (int)Math.Round(frameH * 0.25);
            int roiH = (int)Math.Round(frameH * 0.50);

            using Mat roi = new Mat(frame, new Rect(roiX, roiY, roiW, roiH));
            return DetectCastBarROI(roi, frameH, roiX, roiY, theme, generateDebug);
        }
        catch
        {
            return res;
        }
    }

    /// <summary>
    /// Cast meter detection on a pre-cropped frame. Pass the same <paramref name="reader"/> for every frame of one
    /// cast so that it keeps following the meter it found.
    /// </summary>
    public CastBarResult DetectCastBarROI(Mat roi, int fullClientH = 0, int roiOffsetX = 0, int roiOffsetY = 0,
        MinigameTheme theme = MinigameTheme.Default, bool generateDebug = true, CastMeterReader? reader = null)
    {
        var res = new CastBarResult();
        if (roi == null || roi.Empty()) return res;
        CastMeterReading? reading = (reader ?? new CastMeterReader()).Read(roi);
        if (reading is { } meter)
        {
            Rect bar = meter.Bounds;
            res.Found = true;
            res.FillPercent = meter.FillPercent;
            res.GreenY = roiOffsetY + bar.Y;
            res.WhiteBottom = roiOffsetY + bar.Bottom - 1;
            res.WhiteTop = res.WhiteBottom - (int)Math.Round((bar.Height - 1) * meter.FillPercent / 100.0);
            res.BarBounds = new Rect(roiOffsetX + bar.X, roiOffsetY + bar.Y, bar.Width, bar.Height);
        }
        if (!generateDebug) return res;

        Mat dbg = roi.Clone();
        if (reading is { } shown)
        {
            Rect bar = shown.Bounds;
            int fillY = res.WhiteTop - roiOffsetY;
            Cv2.Rectangle(dbg, new Rect(bar.X - 2, bar.Y - 2, bar.Width + 4, bar.Height + 4), Scalar.FromRgb(0, 255, 128), 1);
            Cv2.Line(dbg, new Point(bar.X - 20, fillY), new Point(bar.Right + 20, fillY), Scalar.FromRgb(0, 229, 255), 2);
            Cv2.PutText(dbg, $"CAST POWER: {res.FillPercent:F0}%", new Point(10, 25), HersheyFonts.HersheySimplex, 0.55,
                res.FillPercent >= 94.0 ? Scalar.FromRgb(0, 230, 118) : Scalar.FromRgb(0, 229, 255), 2);
        }
        else
        {
            Cv2.PutText(dbg, "SEARCHING FOR CAST POWER BAR...", new Point(10, 25),
                HersheyFonts.HersheySimplex, 0.45, Scalar.FromRgb(148, 163, 184), 1);
        }
        res.AnnotatedFrame = dbg;
        return res;
    }

    public enum UIColorType
    {
        GreenButton,
        RedCloseButton,
        WhiteButton,
        WhiteText
    }

    public (bool Found, Point Pt) DynamicUISnapWithStatus(Mat fullFrame, int expectedX, int expectedY, UIColorType targetType, int searchRadius = 0)
    {
        try
        {
            int effectiveRadius = searchRadius > 0 
                ? searchRadius 
                : Math.Max(25, (int)Math.Round(fullFrame.Height * 0.070));

            int roiX = Math.Max(0, expectedX - effectiveRadius);
            int roiY = Math.Max(0, expectedY - effectiveRadius);
            int roiW = Math.Min(fullFrame.Width - roiX, effectiveRadius * 2);
            int roiH = Math.Min(fullFrame.Height - roiY, effectiveRadius * 2);

            if (roiW <= 0 || roiH <= 0) return (false, new Point(expectedX, expectedY));

            using Mat roi = new Mat(fullFrame, new Rect(roiX, roiY, roiW, roiH));
            
            using Mat mask = new Mat();
            mask.Create(roi.Size(), MatType.CV_8UC1);
            mask.SetTo(Scalar.All(0));

            using var hsvRoi = new Mat();
            if (roi.Channels() == 4)
            {
                using var bgrRoi = new Mat();
                Cv2.CvtColor(roi, bgrRoi, ColorConversionCodes.BGRA2BGR);
                Cv2.CvtColor(bgrRoi, hsvRoi, ColorConversionCodes.BGR2HSV);
            }
            else
            {
                Cv2.CvtColor(roi, hsvRoi, ColorConversionCodes.BGR2HSV);
            }

            if (targetType == UIColorType.WhiteText)
            {
                // Thin prompt lettering disappears under the button morphology filter.
                // Callers must restrict this ROI to a separately verified text identity.
                Cv2.InRange(hsvRoi, new Scalar(0, 0, 190), new Scalar(180, 65, 255), mask);
                var moments = Cv2.Moments(mask, true);
                if (moments.M00 < 3) return (false, new Point(expectedX, expectedY));
                return (true, new Point(roiX + (int)Math.Round(moments.M10 / moments.M00),
                    roiY + (int)Math.Round(moments.M01 / moments.M00)));
            }
            if (targetType == UIColorType.WhiteButton)
            {
                Cv2.InRange(hsvRoi, new Scalar(0, 0, 220), new Scalar(180, 35, 255), mask);
            }
            else if (targetType == UIColorType.GreenButton)
            {
                // Green button in HSV: H in [35, 85], S >= 60, V >= 60
                Cv2.InRange(hsvRoi, new Scalar(35, 60, 60), new Scalar(85, 255, 255), mask);
            }
            else if (targetType == UIColorType.RedCloseButton)
            {
                // Red close button in HSV (wraps around 0/180): H in [0, 10] or [170, 180]
                using var mask1 = new Mat();
                using var mask2 = new Mat();
                Cv2.InRange(hsvRoi, new Scalar(0, 70, 70), new Scalar(10, 255, 255), mask1);
                Cv2.InRange(hsvRoi, new Scalar(170, 70, 70), new Scalar(180, 255, 255), mask2);
                Cv2.BitwiseOr(mask1, mask2, mask);
            }

            using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(3, 3));
            using var cleanMask = new Mat();
            Cv2.MorphologyEx(mask, cleanMask, MorphTypes.Open, kernel);

            Cv2.FindContours(cleanMask, out Point[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
            
            Rect? bestRect = null;
            double maxArea = 0;
            // Area threshold scales with viewport height relative to 1080p base
            double minArea = Math.Max(10.0, 20.0 * Math.Pow(fullFrame.Height / 1080.0, 2));

            foreach (var cnt in contours)
            {
                double area = Cv2.ContourArea(cnt);
                if (area >= minArea && area > maxArea)
                {
                    maxArea = area;
                    bestRect = Cv2.BoundingRect(cnt);
                }
            }

            if (bestRect.HasValue)
            {
                int localCx = bestRect.Value.X + (bestRect.Value.Width / 2);
                int localCy = bestRect.Value.Y + (bestRect.Value.Height / 2);
                return (true, new Point(roiX + localCx, roiY + localCy));
            }
        }
        catch { }

        return (false, new Point(expectedX, expectedY));
    }

    public Point DynamicUISnap(Mat fullFrame, int expectedX, int expectedY, UIColorType targetType, int searchRadius = 0)
    {
        return DynamicUISnapWithStatus(fullFrame, expectedX, expectedY, targetType, searchRadius).Pt;
    }

    private static RodDetectionResult? DetectOutlinedHotbarSlot(Mat frame, int slotNum, int viewportHeight)
    {
        int bandHeight = Math.Min(frame.Height, Math.Max(24, (int)Math.Round(viewportHeight * 0.20)));
        int bandY = frame.Height - bandHeight;
        using var band = new Mat(frame, new Rect(0, bandY, frame.Width, bandHeight));
        using var bgr = new Mat();
        if (band.Channels() == 4) Cv2.CvtColor(band, bgr, ColorConversionCodes.BGRA2BGR);
        else band.CopyTo(bgr);
        using var hsv = new Mat();
        using var white = new Mat();
        Cv2.CvtColor(bgr, hsv, ColorConversionCodes.BGR2HSV);
        Cv2.InRange(hsv, new Scalar(0, 0, 190), new Scalar(180, 50, 255), white);
        Cv2.FindContours(white, out Point[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        var candidates = new List<(Rect Bounds, int Index, double Pitch)>();
        foreach (var contour in contours)
        {
            Rect box = Cv2.BoundingRect(contour);
            if (box.Width < Math.Max(16, viewportHeight * 0.025) || box.Width > viewportHeight * 0.16 ||
                Math.Abs(box.Width - box.Height) > box.Width * 0.12 ||
                bandHeight - box.Bottom > Math.Max(8, viewportHeight * 0.025)) continue;
            int edge = Math.Max(1, (int)Math.Round(box.Width * 0.035));
            using var top = new Mat(white, new Rect(box.X, box.Y, box.Width, edge));
            using var bottom = new Mat(white, new Rect(box.X, box.Bottom - edge, box.Width, edge));
            using var left = new Mat(white, new Rect(box.X, box.Y, edge, box.Height));
            using var right = new Mat(white, new Rect(box.Right - edge, box.Y, edge, box.Height));
            if (Cv2.CountNonZero(top) < box.Width * 0.75 || Cv2.CountNonZero(bottom) < box.Width * 0.75 ||
                Cv2.CountNonZero(left) < box.Height * 0.75 || Cv2.CountNonZero(right) < box.Height * 0.75) continue;
            using var interior = new Mat(white, new Rect(box.X + edge, box.Y + edge, box.Width - edge * 2, box.Height - edge * 2));
            if (Cv2.CountNonZero(interior) > interior.Total() * 0.50) continue;
            double pitch = box.Width + Math.Max(1, box.Width * 0.015);
            double indexOffset = (box.X + box.Width / 2.0 - frame.Width / 2.0) / pitch;
            int index = (int)Math.Round(indexOffset) + 5;
            if (index < 1 || index > 9 || Math.Abs(indexOffset - (index - 5)) > 0.18) continue;
            candidates.Add((box, index, pitch));
        }
        // More than one selected square is ambiguous (overlay or unknown UI).
        if (candidates.Count != 1) return null;
        var candidate = candidates[0];
        int slotX = candidate.Bounds.X + (int)Math.Round((slotNum - candidate.Index) * candidate.Pitch);
        var slot = new Rect(slotX, bandY + candidate.Bounds.Y, candidate.Bounds.Width, candidate.Bounds.Height);
        int hotbarX = candidate.Bounds.X - (int)Math.Round((candidate.Index - 1) * candidate.Pitch);
        int hotbarWidth = (int)Math.Round(8 * candidate.Pitch) + candidate.Bounds.Width;
        if (hotbarX < 0 || hotbarX + hotbarWidth > frame.Width) return null;
        return new RodDetectionResult
        {
            HotbarFound = true, GeometryConfirmed = true, IsEquipped = candidate.Index == slotNum,
            HotbarBounds = new Rect(hotbarX, slot.Y, hotbarWidth, slot.Height),
            SlotBounds = slot, SlotCenter = new Point(slot.X + slot.Width / 2, slot.Y + slot.Height / 2)
        };
    }

    /// <summary>
    /// The outermost pixel of a slot is near-black until the slot is selected, when it turns white.
    /// True when a bright scene, that dark line and the slot's gray body follow each other on every side.
    /// </summary>
    private static bool HasUnselectedSlotEdge(Mat frame, Rect slot)
    {
        using var gray = new Mat();
        int reach = Math.Max(6, slot.Width / 8);
        var area = new Rect(slot.X - reach, slot.Y - reach, slot.Width + 2 * reach, slot.Height + 2 * reach)
            & new Rect(0, 0, frame.Width, frame.Height);
        if (area.Width < 20 || area.Height < 20) return false;
        using (var region = new Mat(frame, area))
            Cv2.CvtColor(region, gray, frame.Channels() == 4 ? ColorConversionCodes.BGRA2GRAY : ColorConversionCodes.BGR2GRAY);
        int middleX = gray.Width / 2, middleY = gray.Height / 2;
        // Walk outward along several lines per side. Lettering and item art spoil some of them.
        bool Side(int stepX, int stepY)
        {
            int dark = 0, lines = 0;
            for (int offset = -slot.Width / 3; offset <= slot.Width / 3; offset += Math.Max(2, slot.Width / 16), lines++)
            {
                int x = middleX + (stepX == 0 ? offset : 0), y = middleY + (stepY == 0 ? offset : 0);
                int start = slot.Width / 2 - reach;
                for (int d = start; d <= slot.Width / 2 + reach; d++)
                {
                    int px = x + stepX * d, py = y + stepY * d;
                    int ox = px + stepX, oy = py + stepY, ix = px - stepX * 2, iy = py - stepY * 2;
                    if (ox < 0 || oy < 0 || ox >= gray.Width || oy >= gray.Height || ix < 0 || iy < 0 || ix >= gray.Width || iy >= gray.Height) continue;
                    int edge = gray.At<byte>(py, px), outside = gray.At<byte>(oy, ox), inside = gray.At<byte>(iy, ix);
                    if (edge <= 45 && outside >= 130 && inside >= edge + 8 && inside <= 120) { dark++; break; }
                }
            }
            return dark >= lines * .6;
        }
        return (Side(-1, 0) ? 1 : 0) + (Side(1, 0) ? 1 : 0) + (Side(0, -1) ? 1 : 0) + (Side(0, 1) ? 1 : 0) >= 3;
    }

    private static RodDetectionResult? DetectUnselectedHotbarRow(Mat frame, int slotNum, int viewportHeight)
    {
        int bandHeight = Math.Min(frame.Height, Math.Max(32, (int)(viewportHeight * .13)));
        int bandY = frame.Height - bandHeight;
        using var band = new Mat(frame, new Rect(0, bandY, frame.Width, bandHeight));
        using var gray = new Mat(); using var edges = new Mat();
        Cv2.CvtColor(band, gray, band.Channels() == 4 ? ColorConversionCodes.BGRA2GRAY : ColorConversionCodes.BGR2GRAY);
        Cv2.Canny(gray, edges, 35, 90);
        Cv2.FindContours(edges, out Point[][] contours, out _, RetrievalModes.List, ContourApproximationModes.ApproxSimple);
        var boxes = contours.Select(Cv2.BoundingRect).Where(b =>
            b.Width >= Math.Max(20, viewportHeight * .025) && b.Width <= viewportHeight * .12 &&
            Math.Abs(b.Width - b.Height) <= b.Width * .12 &&
            bandHeight - b.Bottom <= Math.Max(8, viewportHeight * .025)).ToArray();
        foreach (var seed in boxes)
        {
            double pitch = seed.Width + Math.Max(1, seed.Width * .015);
            int left = (int)Math.Round(frame.Width / 2.0 - 4 * pitch - seed.Width / 2.0);
            int matched = 0;
            for (int i = 0; i < 9; i++)
                if (boxes.Any(b => Math.Abs(b.X - (left + i * pitch)) <= 3 &&
                    Math.Abs(b.Y - seed.Y) <= 2 && Math.Abs(b.Width - seed.Width) <= 2)) matched++;
            // A single square or scenery is insufficient: require most of the
            // centered, equally spaced nine-slot row in this fresh frame.
            // Favorite stars and item art can join a slot's contour, so a real
            // nine-slot row need not contain four isolated square contours.
            // Three aligned seeds still need seven independently bordered slots.
            if (matched < 3) continue;
            int bordered = 0;
            for (int i = 0; i < 9; i++)
            {
                int x = (int)Math.Round(left + i * pitch), y = seed.Y;
                int length = seed.Width;
                if (x < 3 || y < 3 || x + length >= edges.Width || y + length > edges.Height) continue;
                int Support(Rect area) { using var pixels = new Mat(edges, area & new Rect(0, 0, edges.Width, edges.Height)); return Cv2.CountNonZero(pixels); }
                int sides = 0;
                if (Support(new Rect(x - 2, y, 5, length)) >= length * .55) sides++;
                if (Support(new Rect(x + length - 3, y, 5, length)) >= length * .55) sides++;
                if (Support(new Rect(x, y - 2, length, 5)) >= length * .55) sides++;
                if (Support(new Rect(x, y + length - 3, length, 5)) >= length * .55) sides++;
                if (sides >= 3) bordered++;
            }
            if (bordered < 7) continue;
            var slot = new Rect((int)Math.Round(left + (slotNum - 1) * pitch), bandY + seed.Y, seed.Width, seed.Height);
            return new RodDetectionResult { HotbarFound = true, GeometryConfirmed = true,
                IsEquipped = false, SlotBounds = slot, SlotCenter = new Point(slot.X + slot.Width / 2, slot.Y + slot.Height / 2),
                HotbarBounds = new Rect(left, slot.Y, (int)Math.Round(8 * pitch) + seed.Width, seed.Height) };
        }
        return null;
    }

    public RodDetectionResult DetectRodEquipped(Mat frame, int slotNum = 1, bool generateDebug = false, int fullViewportHeight = 0)
    {
        var result = new RodDetectionResult();
        if (frame == null || frame.Empty()) return result;

        slotNum = Math.Clamp(slotNum, 1, 9);
        int w = frame.Width;
        int h = frame.Height;
        int midX = w / 2;

        // In Roblox CoreGui, UI elements scale strictly with viewport height (GuiService).
        // If frame is an ROI crop of the bottom region (w/h >= 4.5), calculate full viewport height.
        int vpH = fullViewportHeight > 0 
            ? fullViewportHeight 
            : ((w / (double)h >= 4.5) ? (int)Math.Round(h * 4.0) : h);

        // Desktop CoreGui can retain a fixed-size hotbar in a smaller viewport.
        // Discover its selected square before using the legacy scale estimate.
        var outlinedSlot = DetectOutlinedHotbarSlot(frame, slotNum, vpH);
        if (outlinedSlot != null)
        {
            if (generateDebug)
            {
                outlinedSlot.AnnotatedFrame = frame.Clone();
                Cv2.Rectangle(outlinedSlot.AnnotatedFrame, outlinedSlot.HotbarBounds, Scalar.FromRgb(40, 50, 70), 1);
                Cv2.Rectangle(outlinedSlot.AnnotatedFrame, outlinedSlot.SlotBounds,
                    outlinedSlot.IsEquipped ? Scalar.FromRgb(0, 230, 118) : Scalar.FromRgb(255, 82, 82), 2);
            }
            return outlinedSlot;
        }

        // Center-Anchored Height-Scaled Roblox Hotbar Geometry (Immune to scenery, sand, and aspect ratio)
        // In Roblox Desktop CoreGui, hotbar slots are ~68px wide at 100% DPI.
        // On 16:9 / 16:10 displays (aspect <= 1.95), 9 slots * 68px / 1080 = ~0.5667 * vpH.
        // On 21:9 / 32:9 ultrawide displays (aspect > 1.95), 9 slots * 68px / 1440 = ~0.435 * vpH.
        double aspect = w / (double)vpH;
        double nominalRatio = aspect > 1.95 ? 0.435 : 0.5667;
        int nominalTotalW = Math.Max(50, (int)Math.Round(vpH * nominalRatio));
        double nominalSlotW = nominalTotalW / 9.0;
        int nominalHotbarH = Math.Max(16, (int)Math.Round(vpH * 0.0584));
        int bottomMargin = Math.Max(2, (int)Math.Round(vpH * 0.007));

        int defaultBottom = h - bottomMargin;
        int defaultTop = defaultBottom - nominalHotbarH;

        int hotbarTop = defaultTop;
        int hotbarBottom = defaultBottom;

        // Visual hotbar container discovery using OpenCV native InRange + Row/Col projections
        // Try to visually locate or fine-tune vertical hotbar bounds near screen center
        int scanTop = Math.Max(0, defaultTop - (int)(vpH * 0.025));
        int scanBottom = Math.Min(h - 2, defaultBottom + (int)(vpH * 0.015));
        int sliceRadius = Math.Max(8, (int)Math.Round(vpH * 0.018));
        int stripW = (sliceRadius * 2) + 1;
        int stripH = scanBottom - scanTop + 1;

        if (stripW > 0 && stripH > 0 && (midX - sliceRadius) >= 0 && (midX + sliceRadius) < w)
        {
            Rect vStripRoi = new Rect(midX - sliceRadius, scanTop, stripW, stripH);
            using var vStrip = new Mat(frame, vStripRoi);
            using var vDark = new Mat();
            // Hotbar container background is dark (R,G,B < 80)
            Cv2.InRange(vStrip, new Scalar(0, 0, 0), new Scalar(80, 80, 80), vDark);

            using var rowAvg = new Mat();
            Cv2.Reduce(vDark, rowAvg, ReduceDimension.Column, ReduceTypes.Avg, MatType.CV_32F);

            int detectedTop = -1;
            int detectedBottom = -1;
            int rowCount = rowAvg.Rows;
            for (int i = 0; i < rowCount; i++)
            {
                float val = rowAvg.At<float>(i, 0); // 0 to 255
                if (val >= 165) // 65% dark threshold
                {
                    int y = scanTop + i;
                    if (detectedTop == -1) detectedTop = y;
                    detectedBottom = y;
                }
            }

            int minHotbarH = Math.Max(12, (int)Math.Round(vpH * 0.030));
            if (detectedTop != -1 && (detectedBottom - detectedTop) >= minHotbarH)
            {
                hotbarTop = detectedTop;
                hotbarBottom = detectedBottom;
            }
        }

        // Horizontal Container Bounds:
        // Roblox CoreGui hotbar is STRICTLY HORIZONTALLY CENTERED around midX (clientW / 2).
        // Check if visual contrast scan finds a valid symmetric container, otherwise use center-anchored geometry.
        int topMargin = Math.Max(2, (int)Math.Round((hotbarBottom - hotbarTop) * 0.12));
        int scanY = Math.Clamp(hotbarTop + topMargin, hotbarTop, hotbarBottom);

        int searchRadiusX = (int)Math.Round(vpH * 0.32);
        int searchMinX = Math.Max(0, midX - searchRadiusX);
        int searchMaxX = Math.Min(w - 1, midX + searchRadiusX);
        int searchW = searchMaxX - searchMinX + 1;
        int hStripHeight = Math.Max(1, (int)Math.Round((hotbarBottom - hotbarTop) * 0.3));

        int detectedLeft = -1;
        int detectedRight = -1;

        if (searchW > 0 && scanY + hStripHeight <= h)
        {
            Rect hStripRoi = new Rect(searchMinX, scanY, searchW, hStripHeight);
            using var hStrip = new Mat(frame, hStripRoi);
            using var hDark = new Mat();
            Cv2.InRange(hStrip, new Scalar(0, 0, 0), new Scalar(80, 80, 80), hDark);

            using var colScores = new Mat();
            Cv2.Reduce(hDark, colScores, ReduceDimension.Row, ReduceTypes.Avg, MatType.CV_32F);

            int colCount = colScores.Cols;
            for (int i = 0; i < colCount; i++)
            {
                float val = colScores.At<float>(0, i);
                if (val >= 128)
                {
                    int x = searchMinX + i;
                    if (detectedLeft == -1) detectedLeft = x;
                    detectedRight = x;
                }
            }
        }

        int visualW = (detectedLeft >= 0 && detectedRight > detectedLeft) ? (detectedRight - detectedLeft + 1) : 0;
        int visualCenter = (detectedLeft + detectedRight) / 2;

        // Roblox CoreGui hotbar is strictly horizontally centered around midX (clientW / 2).
        // Across aspect ratios (ultrawide to 16:9), hotbar width ranges from ~0.40*vpH to ~0.58*vpH.
        // A visual container is accepted if symmetric around midX and within the valid hotbar width envelope.
        bool visualValid = visualW >= (int)(vpH * 0.38) &&
                           visualW <= (int)(vpH * 0.62) &&
                           Math.Abs(visualCenter - midX) <= Math.Max(4, (int)(vpH * 0.012));

        int totalW = visualValid ? visualW : nominalTotalW;
        int hotbarLeft = midX - (totalW / 2);
        int hotbarRight = hotbarLeft + totalW - 1;

        Rect hotbarRect = new Rect(hotbarLeft, hotbarTop, totalW, hotbarBottom - hotbarTop + 1);
        double slotW = totalW / 9.0;
        int sLeft = hotbarLeft + (int)Math.Round((slotNum - 1) * slotW);
        int sRight = hotbarLeft + (int)Math.Round(slotNum * slotW);
        Rect slotRect = new Rect(sLeft, hotbarTop, Math.Max(1, sRight - sLeft), hotbarRect.Height);
        Point center = new Point((sLeft + sRight) / 2, (hotbarTop + hotbarBottom) / 2);

        // Native OpenCV Computer Vision: Sample interior of the slot using HSV InRange
        // Inset by 12% to strictly avoid borders and background water
        int insetX = Math.Max(2, (int)Math.Round(slotRect.Width * 0.12));
        int insetY = Math.Max(2, (int)Math.Round(slotRect.Height * 0.12));
        int sampleX = Math.Clamp(slotRect.X + insetX, 0, w - 1);
        int sampleY = Math.Clamp(slotRect.Y + insetY, 0, h - 1);
        int sampleW = Math.Clamp(slotRect.Width - (2 * insetX), 1, w - sampleX);
        int sampleH = Math.Clamp(slotRect.Height - (2 * insetY), 1, h - sampleY);
        Rect sampleRoi = new Rect(sampleX, sampleY, sampleW, sampleH);

        int totalSampleArea = Math.Max(1, sampleRoi.Width * sampleRoi.Height);
        int activePx = 0;

        using (var slotInterior = new Mat(frame, sampleRoi))
        using (var hsv = new Mat())
        using (var maskCyan = new Mat())
        {
            if (slotInterior.Channels() == 4)
            {
                using var bgrInterior = new Mat();
                Cv2.CvtColor(slotInterior, bgrInterior, ColorConversionCodes.BGRA2BGR);
                Cv2.CvtColor(bgrInterior, hsv, ColorConversionCodes.BGR2HSV);
            }
            else
            {
                Cv2.CvtColor(slotInterior, hsv, ColorConversionCodes.BGR2HSV);
            }

            // Active cyan/blue selection glow (Roblox CoreGui selection highlight: H: 90-130, S: 120-255, V: 140-255)
            Cv2.InRange(hsv, new Scalar(90, 120, 140), new Scalar(130, 255, 255), maskCyan);

            // Native population count via OpenCV SIMD
            activePx = Cv2.CountNonZero(maskCyan);
        }

        double activeDensity = (double)activePx / totalSampleArea;
        int minActivePxFloor = Math.Max(4, (int)Math.Round(6 * (vpH / 1080.0)));
        bool isCyanEquipped = activeDensity >= 0.045 && activePx >= minActivePxFloor;

        // Method 2: Roblox Desktop PC White Outline Border
        // When an item is equipped on PC, Roblox draws a solid 1px white border (RGB ~255,255,255) around the slot square.
        bool isWhiteBorderEquipped = false;
        int borderPad = Math.Max(2, (int)Math.Round(vpH * 0.003));
        int slotSquareH = Math.Min(slotRect.Width, slotRect.Height);
        int squareTop = slotRect.Bottom - slotSquareH;
        int borderX = Math.Clamp(slotRect.X - borderPad, 0, w - 1);
        int borderY = Math.Clamp(squareTop - borderPad, 0, h - 1);
        int borderW = Math.Clamp(slotRect.Width + (2 * borderPad), 1, w - borderX);
        int borderH = Math.Clamp(slotSquareH + (2 * borderPad), 1, h - borderY);

        if (borderW > 10 && borderH > 10)
        {
            using var slotBoxMat = new Mat(frame, new Rect(borderX, borderY, borderW, borderH));
            using var slotBoxBgr = new Mat();
            if (slotBoxMat.Channels() == 4)
                Cv2.CvtColor(slotBoxMat, slotBoxBgr, ColorConversionCodes.BGRA2BGR);
            else
                slotBoxMat.CopyTo(slotBoxBgr);

            using var slotBoxHsv = new Mat();
            Cv2.CvtColor(slotBoxBgr, slotBoxHsv, ColorConversionCodes.BGR2HSV);

            using var maskWhite = new Mat();
            Cv2.InRange(slotBoxHsv, new Scalar(0, 0, 190), new Scalar(180, 50, 255), maskWhite);

            Cv2.FindContours(maskWhite, out Point[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
            foreach (var cnt in contours)
            {
                Rect r = Cv2.BoundingRect(cnt);
                if (r.Width >= (slotRect.Width * 0.70) && r.Height >= (slotSquareH * 0.70) &&
                    Math.Abs(r.Width - r.Height) <= Math.Max(8, (int)(slotSquareH * 0.35)))
                {
                    // Snow or sand without a hotbar in front of it is a solid patch, not an outline.
                    using var inside = new Mat(maskWhite, new Rect(r.X + r.Width / 5, r.Y + r.Height / 5, r.Width * 3 / 5, r.Height * 3 / 5));
                    if (Cv2.CountNonZero(inside) > inside.Total() * 0.5) continue;
                    isWhiteBorderEquipped = true;
                    break;
                }
            }
        }

        // A bright scene shows through the gap around every slot and looks like that outline.
        if (isWhiteBorderEquipped && HasUnselectedSlotEdge(frame, slotRect)) isWhiteBorderEquipped = false;

        bool isEquipped = isCyanEquipped || isWhiteBorderEquipped;

        if (!visualValid && !isEquipped)
        {
            var row = DetectUnselectedHotbarRow(frame, slotNum, vpH);
            if (row != null) return row;
        }

        result.HotbarFound = true; // Legacy callers also use this for estimated layout bounds.
        result.GeometryConfirmed = visualValid || isEquipped;
        result.HotbarBounds = hotbarRect;
        result.SlotBounds = slotRect;
        result.SlotCenter = center;
        result.ActivePixels = activePx;
        result.ActiveDensity = activeDensity;
        result.IsEquipped = isEquipped;

        if (generateDebug)
        {
            Mat annotated = frame.Clone();
            // Draw hotbar container
            Cv2.Rectangle(annotated, hotbarRect, Scalar.FromRgb(40, 50, 70), 1);

            // Draw slot box: Green if equipped, Red if unequipped
            Scalar slotColor = isEquipped ? Scalar.FromRgb(0, 230, 118) : Scalar.FromRgb(255, 82, 82);
            Cv2.Rectangle(annotated, slotRect, slotColor, 2);

            // Draw status banner over slot
            string statusTag = isEquipped 
                ? $"ROD #{slotNum}: EQUIPPED ({activeDensity * 100:F0}%)" 
                : $"ROD #{slotNum}: UNEQUIPPED";
            int textY = Math.Max(20, hotbarTop - 8);
            int textX = Math.Max(5, center.X - 65);
            Cv2.PutText(annotated, statusTag, new Point(textX, textY), HersheyFonts.HersheySimplex, 0.50, slotColor, 2);

            result.AnnotatedFrame = annotated;
        }

        return result;
    }

    /// <summary>
    /// Evaluates visual tool toggle state transitions between two frames using OpenCV temporal differential analysis (Cv2.AbsDiff).
    /// Highly resilient against any background scenery (sand, snow, water, transparent CoreGui).
    /// </summary>
    public ToolToggleResult DetectToolToggleDiff(Mat beforeFrame, Mat afterFrame, Rect targetSlotRoi, double minDeltaRatio = 0.03, bool generateDebug = false)
    {
        var result = new ToolToggleResult
        {
            SlotBounds = targetSlotRoi
        };

        if (beforeFrame == null || beforeFrame.Empty() || afterFrame == null || afterFrame.Empty())
            return result;

        int w = beforeFrame.Width;
        int h = beforeFrame.Height;

        int x = Math.Clamp(targetSlotRoi.X, 0, w - 1);
        int y = Math.Clamp(targetSlotRoi.Y, 0, h - 1);
        int slotW = Math.Clamp(targetSlotRoi.Width, 1, w - x);
        int slotH = Math.Clamp(targetSlotRoi.Height, 1, h - y);
        Rect clampedRoi = new Rect(x, y, slotW, slotH);

        result.SlotBounds = clampedRoi;
        result.TotalPixels = clampedRoi.Width * clampedRoi.Height;

        try
        {
            using var slotBefore = new Mat(beforeFrame, clampedRoi);
            using var slotAfter = new Mat(afterFrame, clampedRoi);

            // 1. Calculate absolute pixel difference across all channels
            using var diff = new Mat();
            Cv2.Absdiff(slotBefore, slotAfter, diff);

            // 2. Convert difference to grayscale
            using var diffGray = new Mat();
            if (diff.Channels() == 3)
                Cv2.CvtColor(diff, diffGray, ColorConversionCodes.BGR2GRAY);
            else if (diff.Channels() == 4)
                Cv2.CvtColor(diff, diffGray, ColorConversionCodes.BGRA2GRAY);
            else
                diff.CopyTo(diffGray);

            // 3. Threshold to ignore minor camera / sensor noise (diff intensity > 20)
            using var diffThresh = new Mat();
            Cv2.Threshold(diffGray, diffThresh, 20, 255, ThresholdTypes.Binary);

            // 4. Count changed pixels with native SIMD CountNonZero
            int changedPx = Cv2.CountNonZero(diffThresh);
            double deltaRatio = (double)changedPx / Math.Max(1, result.TotalPixels);

            result.ChangedPixels = changedPx;
            result.DeltaRatio = deltaRatio;
            result.ToggleDetected = deltaRatio >= minDeltaRatio;

            if (generateDebug)
            {
                Mat annotated = afterFrame.Clone();
                Scalar boxColor = result.ToggleDetected ? Scalar.FromRgb(0, 230, 118) : Scalar.FromRgb(255, 82, 82);
                Cv2.Rectangle(annotated, clampedRoi, boxColor, 2);

                string tag = result.ToggleDetected 
                    ? $"TOOL TOGGLE CONFIRMED ({deltaRatio * 100:F1}%)" 
                    : $"NO TOGGLE ({deltaRatio * 100:F1}%)";
                int textY = Math.Max(20, clampedRoi.Y - 6);
                int textX = Math.Max(5, clampedRoi.X - 50);
                Cv2.PutText(annotated, tag, new Point(textX, textY), HersheyFonts.HersheySimplex, 0.45, boxColor, 1);

                result.AnnotatedFrame = annotated;
            }
        }
        catch
        {
            // Graceful fallback
        }

        return result;
    }

    /// <summary>
    /// Detects the main catch notification prefix ("You just caught a...").
    /// Companion "Extra!" rewards do not confirm the player's reel outcome.
    /// appearing above the minigame track area at the conclusion of a successful catch.
    /// Returns true if a catch banner is confirmed, false if the fish escaped or no catch occurred.
    /// </summary>
    private static readonly Lazy<Mat> CatchPrefix = new(() => LoadGrayTemplate("catch_prefix.png"));
    private static readonly Lazy<Mat> LiveCatchPrefix = new(() => LoadGrayTemplate("catch_prefix_live.png"));
    private static readonly Lazy<Mat> MaximizedCatchPrefix = new(() => LoadGrayTemplate("catch_prefix_maximized.png"));
    private static readonly Lazy<Mat> WindowedCatchPrefix = new(() => LoadGrayTemplate("catch_prefix_1009.png"));
    private static readonly Lazy<Mat> SandCatchPrefix = new(() => LoadGrayTemplate("catch_prefix_sand.png"));
    private static readonly Lazy<Mat> CompanionCatchPrefix = new(() => LoadGrayTemplate("companion_catch_prefix.png"));

    private static bool DetectCompanionCatchNotification(Mat track, double viewportHeight)
    {
        // Companion rewards can overlap luring. Their lettering must never
        // become a control bar or count as a player catch.
        int bottom = Math.Min(track.Height, (int)(viewportHeight * .11));
        int halfWidth = Math.Min(track.Width / 2, (int)(viewportHeight * .55));
        if (bottom <= 0 || halfWidth <= 0) return false;
        using var roi = new Mat(track, new Rect(track.Width / 2 - halfWidth, 0, halfWidth * 2, bottom));
        if (!HasNotificationLettering(roi, viewportHeight)) return false;
        using var gray = new Mat();
        Cv2.CvtColor(roi, gray, ColorConversionCodes.BGR2GRAY);
        using var scaled = new Mat();
        using var scores = new Mat();
        var template = CompanionCatchPrefix.Value;
        foreach (double scale in new[] { 1.0, viewportHeight / 1369.0 }.Distinct())
        {
            Cv2.Resize(template, scaled, new Size(Math.Max(1, (int)Math.Round(template.Width * scale)),
                Math.Max(1, (int)Math.Round(template.Height * scale))));
            if (scaled.Width > gray.Width || scaled.Height > gray.Height) continue;
            Cv2.MatchTemplate(gray, scaled, scores, TemplateMatchModes.CCoeffNormed);
            Cv2.MinMaxLoc(scores, out _, out double confidence);
            if (double.IsFinite(confidence) && confidence >= .85) return true;
        }
        return false;
    }

    private static bool HasNotificationLettering(Mat roi, double height)
    {
        using var hsv = new Mat();
        using var mask = new Mat();
        Cv2.CvtColor(roi, hsv, ColorConversionCodes.BGR2HSV);
        Cv2.InRange(hsv, new Scalar(0, 0, 160), new Scalar(179, 85, 255), mask);
        Cv2.FindContours(mask, out Point[][] letters, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        int count = 0;
        foreach (var letter in letters)
        {
            var box = Cv2.BoundingRect(letter);
            if (box.Height >= height * .006 && box.Height <= height * .04 &&
                box.Width >= height * .001 && box.Width <= height * .04 && box.Width < box.Height * 3)
                count++;
            if (count >= 3) return true;
        }
        return false;
    }
    private static readonly Lazy<Mat> RuinousHotbarLabel = new(() => LoadGrayTemplate("ruinous_hotbar_label.png"));

    internal static bool ShowsEquippedRuinousOath(Mat frame, RodDetectionResult rod)
    {
        if (!rod.IsEquipped || !rod.GeometryConfirmed || rod.SlotBounds.Width < 8 || rod.SlotBounds.Height < 8)
            return false;
        var slot = rod.SlotBounds & new Rect(0, 0, frame.Width, frame.Height);
        if (slot != rod.SlotBounds) return false;
        // Exclude the bright selection outline so the word is its own component.
        int inset = Math.Max(2, slot.Width / 24);
        if (slot.Height <= 2 * inset) return false;
        using var label = new Mat(frame, new Rect(slot.X + inset, slot.Y + inset,
            slot.Width - 2 * inset, slot.Height - 2 * inset));
        return ObservedGlyphMatcher.Find(label, RuinousHotbarLabel.Value, ObservedGlyphMatcher.Ink.White, .93).Found;
    }

    private static Mat LoadGrayTemplate(string name)
    {
        using var stream = typeof(VisionProcessor).Assembly.GetManifestResourceStream("FischMacroCS.Assets." + name)
            ?? throw new InvalidOperationException($"Missing vision template {name}");
        using var bytes = new System.IO.MemoryStream(); stream.CopyTo(bytes);
        using var color = Cv2.ImDecode(bytes.ToArray(), ImreadModes.Color);
        var gray = new Mat(); Cv2.CvtColor(color, gray, ColorConversionCodes.BGR2GRAY);
        return gray;
    }

    public bool DetectCatchNotification(Mat frame, int viewportHeight = 0)
        => DetectCatchNotification(frame, viewportHeight, out _);

    // The text is drawn over the scene, so comparing plain brightness measures the
    // background too: the same banner scored .54 to .80 depending on what was behind
    // it. Thin bright strokes stay comparable over water, snow and wood. A companion
    // reward shares "caught a" and loot shares "You just", so each part must match by itself.
    private static bool MatchesPlayerCatchStrokes(Mat gray, double height)
    {
        using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(5, 5));
        using var strokes = new Mat();
        using var pattern = new Mat();
        using var scores = new Mat();
        Cv2.MorphologyEx(gray, strokes, MorphTypes.TopHat, kernel);
        foreach (double scale in new[] { 1.0, height / 1369.0 }.Distinct())
        {
            foreach (var template in new[] { MaximizedCatchPrefix.Value, SandCatchPrefix.Value })
            {
                using var sized = new Mat();
                Cv2.Resize(template, sized, new Size(Math.Max(1, (int)Math.Round(template.Width * scale)),
                    Math.Max(1, (int)Math.Round(template.Height * scale))));
                if (sized.Width > strokes.Width || sized.Height > strokes.Height) continue;
                Cv2.MorphologyEx(sized, pattern, MorphTypes.TopHat, kernel);
                Cv2.MatchTemplate(strokes, pattern, scores, TemplateMatchModes.CCoeffNormed);
                Cv2.MinMaxLoc(scores, out _, out double phrase, out _, out var at);
                if (!double.IsFinite(phrase) || phrase < .5) continue;
                int split = (int)(pattern.Width * .38);
                if (PartMatches(0, split) && PartMatches(split, pattern.Width - split)) return true;

                bool PartMatches(int from, int width)
                {
                    using var part = new Mat(pattern, new Rect(from, 0, width, pattern.Height));
                    var near = new Rect(at.X + from - 1, at.Y - 1, width + 3, part.Height + 3) & new Rect(0, 0, strokes.Width, strokes.Height);
                    using var candidate = new Mat(strokes, near);
                    using var score = new Mat();
                    Cv2.MatchTemplate(candidate, part, score, TemplateMatchModes.CCoeffNormed);
                    Cv2.MinMaxLoc(score, out _, out double best);
                    return double.IsFinite(best) && best >= .5;
                }
            }
        }
        return false;
    }

    private bool DetectCatchNotification(Mat frame, int viewportHeight, out bool hasLettering)
    {
        hasLettering = false;
        if (frame == null || frame.Empty() || frame.Width < 50 || frame.Height < 40) return false;
        double height = viewportHeight > 0 ? viewportHeight : frame.Height / .17;
        // Companion fish and bait rewards push the player banner to the
        // top of the captured track. Keep its entire prefix for matching.
        int top = 0;
        int bottom = Math.Min(frame.Height, (int)(height * .11));
        int halfWidth = Math.Min(frame.Width / 2, (int)(height * .55));
        if (bottom <= top || halfWidth <= 0) return false;
        using var roi = new Mat(frame, new Rect(frame.Width / 2 - halfWidth, top, halfWidth * 2, bottom - top));
        // A player catch prefix has several small white letter components.
        // Reject an ordinary solid reel bar before running the larger template
        // searches; some live reels legitimately have no visible progress meter.
        hasLettering = HasNotificationLettering(roi, height);
        using var gray = new Mat(); Cv2.CvtColor(roi, gray, ColorConversionCodes.BGR2GRAY);
        // A banner that is fading in is too dim for the lettering check, and the stroke
        // search is cheap enough to run without it.
        if (MatchesPlayerCatchStrokes(gray, height)) return true;
        if (!hasLettering) return false;
        using var scaled = new Mat();
        // Match the actual player catch phrase; arbitrary bright contours
        // and companion rewards are not evidence.
        using var scores = new Mat();
        // The notification animates its font size; use reviewed settled and
        // enlarged and maximized variants at their original viewport heights.
        using var nominatedPattern = new Mat();
        double nomination = 0;
        Point nominatedAt = default;
        void Nominate(Mat pattern,double confidence,Point at)
        {
            if(!double.IsFinite(confidence) || confidence<.65 || confidence<=nomination)return;
            nomination=confidence;nominatedAt=at;pattern.CopyTo(nominatedPattern);
        }
        bool MatchStrokes()
        {
            // Bright water changes the background behind the translucent text.
            // Correlation nominates a location; independently compare the local
            // bright letter strokes there, preserving the player phrase identity.
            if(nomination<.65)return false;
            using var candidate=new Mat(gray,new Rect(nominatedAt,nominatedPattern.Size()));
            using var contrast=new Mat();using var strokes=new Mat();using var contrastScores=new Mat();
            using var contrastKernel=Cv2.GetStructuringElement(MorphShapes.Rect,new Size(5,5));
            Cv2.MorphologyEx(candidate,contrast,MorphTypes.TopHat,contrastKernel);
            Cv2.MorphologyEx(nominatedPattern,strokes,MorphTypes.TopHat,contrastKernel);
            Cv2.MatchTemplate(contrast,strokes,contrastScores,TemplateMatchModes.CCoeffNormed);
            Cv2.MinMaxLoc(contrastScores,out _,out double confidence);
            return double.IsFinite(confidence) && confidence>=.86;
        }
        foreach (var (template, referenceHeight) in new[] { (LiveCatchPrefix.Value, 1353.0), (CatchPrefix.Value, 1353.0), (MaximizedCatchPrefix.Value, 1369.0), (WindowedCatchPrefix.Value, 1009.0), (SandCatchPrefix.Value, 1369.0) })
        {
            bool strokeTemplate=ReferenceEquals(template,MaximizedCatchPrefix.Value);
            // Roblox quantizes glyph sizes: changing viewport height by 16 pixels
            // can leave the text unchanged. Resampling that exact glyph destroys
            // correlation, so also compare the reviewed native-size template.
            bool nativeCompared=template.Width <= gray.Width && template.Height <= gray.Height;
            if (nativeCompared)
            {
                Cv2.MatchTemplate(gray, template, scores, TemplateMatchModes.CCoeffNormed);
                Cv2.MinMaxLoc(scores, out _, out double nativeMatch,out _,out var nativeAt);
                if (double.IsFinite(nativeMatch) && nativeMatch >= .78) return true;
                if(strokeTemplate)Nominate(template,nativeMatch,nativeAt);
            }
            double scale = height / referenceHeight;
            Cv2.Resize(template, scaled, new Size(Math.Max(1, (int)Math.Round(template.Width * scale)),
                Math.Max(1, (int)Math.Round(template.Height * scale))));
            if (scaled.Width > gray.Width || scaled.Height > gray.Height) continue;
            // Resizing to the native dimensions is an exact copy; the same
            // pixels and confidence were already checked immediately above.
            if(!nativeCompared || scaled.Size()!=template.Size())
            {
                Cv2.MatchTemplate(gray, scaled, scores, TemplateMatchModes.CCoeffNormed);
                Cv2.MinMaxLoc(scores, out _, out double match,out _,out var at);
                if (double.IsFinite(match) && match >= .78) return true;
                if(strokeTemplate)Nominate(scaled,match,at);
            }
            // The banner animation settles between the reviewed pixel sizes.
            // A 1% width change spans several glyph pixels across this phrase;
            // match nearby sizes with a stricter identity threshold.
            foreach (double adjustment in new[] { .99, 1.01, .98, 1.02 })
            {
                Cv2.Resize(template, scaled, new Size(Math.Max(1, (int)Math.Round(template.Width * scale * adjustment)),
                    Math.Max(1, (int)Math.Round(template.Height * scale * adjustment))));
                if (scaled.Width > gray.Width || scaled.Height > gray.Height) continue;
                Cv2.MatchTemplate(gray, scaled, scores, TemplateMatchModes.CCoeffNormed);
                Cv2.MinMaxLoc(scores, out _, out double adjustedMatch,out _,out var adjustedAt);
                if (double.IsFinite(adjustedMatch) && adjustedMatch >= .85) return true;
                if(strokeTemplate)Nominate(scaled,adjustedMatch,adjustedAt);
            }
            if(strokeTemplate && MatchStrokes())return true;
        }
        return false;
    }
}
