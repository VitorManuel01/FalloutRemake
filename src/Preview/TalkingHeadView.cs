using System;
using System.Collections.Generic;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Renders a Fallout 2 Talking Head viewport (<c>388x200</c> native coordinates):
/// background <c>.frm</c>, animated idle fidgets, mood transitions, and <c>.lip</c>-driven
/// phoneme mouth frames synchronized with voice playback.
/// </summary>
public partial class TalkingHeadView : Control
{
    private const double FidgetFpsInterval = 0.10; // Fallout 2 CE 10 Hz head fidget timer.

    private readonly TextureRect _background = new()
    {
        StretchMode = TextureRect.StretchModeEnum.Scale,
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        MouseFilter = MouseFilterEnum.Ignore
    };

    private readonly TextureRect _head = new()
    {
        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        MouseFilter = MouseFilterEnum.Ignore
    };

    private readonly Dictionary<(DecodedFrmAnimation Anim, int Frame), ImageTexture> _frameTextures = new();
    private ImageTexture? _backgroundTexture;
    private TalkingHeadAssets? _assets;

    private CameronHeadMood _currentMood = CameronHeadMood.Neutral;
    private CameronHeadMood _targetMood = CameronHeadMood.Neutral;

    private readonly Queue<DecodedFrmAnimation> _transitionQueue = new();
    private DecodedFrmAnimation? _activeFidget;
    private int _fidgetFrame;
    private double _frameTimer;
    private double _nextFidgetDelay = 2.5;

    private LipSyncData? _activeLip;
    private Func<double>? _speechClock;
    private Func<bool>? _speechPlaying;

    public int CurrentMouthFrame { get; private set; }
    public CameronHeadMood CurrentMood => _targetMood;
    public CameronHeadMood VisualMood => _currentMood;
    public bool HasAssets => _assets != null;

    public override void _Ready()
    {
        CustomMinimumSize = new Vector2(TalkingHeadArt.HeadViewportWidth, TalkingHeadArt.HeadViewportHeight);
        Size = CustomMinimumSize;
        ClipContents = true;
        MouseFilter = MouseFilterEnum.Ignore;

        _background.Size = Size;
        AddChild(_background);
        AddChild(_head);
        RefreshVisualFrame();
    }

    public void Configure(TalkingHeadAssets? assets)
    {
        ClearTextures();
        _assets = assets;
        _currentMood = CameronHeadMood.Neutral;
        _targetMood = CameronHeadMood.Neutral;
        _transitionQueue.Clear();
        _activeFidget = null;
        _activeLip = null;
        _speechClock = null;
        _speechPlaying = null;
        CurrentMouthFrame = 0;

        if (_assets != null)
        {
            _backgroundTexture = BuildTexture(_assets.Background);
            _background.Texture = _backgroundTexture;
        }
        else
        {
            _background.Texture = null;
            _head.Texture = null;
        }
        RefreshVisualFrame();
    }

    public void SetMood(CameronHeadMood mood)
    {
        if (_targetMood == mood) return;
        _targetMood = mood;
        if (_assets == null)
        {
            _currentMood = mood;
            return;
        }

        _transitionQueue.Clear();
        if (_currentMood == CameronHeadMood.Good && mood != CameronHeadMood.Good && _assets.GoodToNeutral != null)
            _transitionQueue.Enqueue(_assets.GoodToNeutral);
        else if (_currentMood == CameronHeadMood.Bad && mood != CameronHeadMood.Bad && _assets.BadToNeutral != null)
            _transitionQueue.Enqueue(_assets.BadToNeutral);

        if (mood == CameronHeadMood.Good && _currentMood != CameronHeadMood.Good && _assets.NeutralToGood != null)
            _transitionQueue.Enqueue(_assets.NeutralToGood);
        else if (mood == CameronHeadMood.Bad && _currentMood != CameronHeadMood.Bad && _assets.NeutralToBad != null)
            _transitionQueue.Enqueue(_assets.NeutralToBad);

        if (_transitionQueue.Count > 0)
        {
            _activeFidget = _transitionQueue.Dequeue();
            _fidgetFrame = 0;
            _frameTimer = 0;
        }
        else
        {
            _currentMood = mood;
        }
        RefreshVisualFrame();
    }

    public void StartSpeech(LipSyncData? lip, Func<double> getPlaybackSeconds, Func<bool> isPlaying)
    {
        _activeLip = lip;
        _speechClock = getPlaybackSeconds;
        _speechPlaying = isPlaying;
        _activeFidget = null;
        _fidgetFrame = 0;
        _frameTimer = 0;
        CurrentMouthFrame = 0;
        RefreshVisualFrame();
    }

    public void StopSpeech()
    {
        _activeLip = null;
        _speechClock = null;
        _speechPlaying = null;
        CurrentMouthFrame = 0;
        _nextFidgetDelay = NextFidgetWait();
        RefreshVisualFrame();
    }

    public override void _Process(double delta)
    {
        if (_assets == null) return;

        if (_speechPlaying != null && _speechClock != null && _speechPlaying())
        {
            double seconds = Math.Max(0.0, _speechClock());
            int mouth = _activeLip?.MouthFrameAtSeconds(seconds) ?? 0;
            if (mouth != CurrentMouthFrame)
            {
                CurrentMouthFrame = mouth;
                RefreshVisualFrame();
            }
            return;
        }

        if (_speechPlaying != null)
        {
            StopSpeech();
            return;
        }

        if (_activeFidget != null)
        {
            _frameTimer += delta;
            if (_frameTimer >= FidgetFpsInterval)
            {
                _frameTimer -= FidgetFpsInterval;
                _fidgetFrame++;
                if (_fidgetFrame >= _activeFidget.Frames.Length)
                {
                    if (_transitionQueue.Count > 0)
                    {
                        _activeFidget = _transitionQueue.Dequeue();
                        _fidgetFrame = 0;
                    }
                    else
                    {
                        _currentMood = _targetMood;
                        _activeFidget = null;
                        _fidgetFrame = 0;
                        _nextFidgetDelay = NextFidgetWait();
                    }
                }
                RefreshVisualFrame();
            }
            return;
        }

        _nextFidgetDelay -= delta;
        if (_nextFidgetDelay <= 0)
        {
            DecodedFrmAnimation? next = PickIdleFidget(_currentMood);
            if (next != null && next.Frames.Length > 0)
            {
                _activeFidget = next;
                _fidgetFrame = 0;
                _frameTimer = 0;
                RefreshVisualFrame();
            }
            else
            {
                _nextFidgetDelay = NextFidgetWait();
            }
        }
    }

    public void RefreshVisualFrame()
    {
        if (_assets == null) return;

        DecodedFrmAnimation anim;
        int frameIndex;

        if (_activeFidget != null && _fidgetFrame < _activeFidget.Frames.Length)
        {
            anim = _activeFidget;
            frameIndex = _fidgetFrame;
        }
        else
        {
            anim = MouthAnimation(_currentMood);
            frameIndex = Math.Clamp(CurrentMouthFrame, 0, Math.Max(0, anim.Frames.Length - 1));
        }

        if (anim.Frames.Length == 0) return;

        DecodedFrmFrame frame = anim.Frames[frameIndex];
        int dx = 0, dy = 0;
        for (int i = 0; i <= frameIndex; i++)
        {
            dx += anim.Frames[i].OffsetX;
            dy += anim.Frames[i].OffsetY;
        }

        _head.Texture = GetOrBuildTexture(anim, frameIndex, frame);
        _head.Position = new Vector2(
            (TalkingHeadArt.HeadViewportWidth - frame.Width) * 0.5f + anim.ShiftX + dx,
            (TalkingHeadArt.HeadViewportHeight - frame.Height) + anim.ShiftY + dy);
        _head.Size = new Vector2(frame.Width, frame.Height);
    }

    private DecodedFrmAnimation MouthAnimation(CameronHeadMood mood) => mood switch
    {
        CameronHeadMood.Good => _assets!.GoodMouth ?? _assets.NeutralMouth,
        CameronHeadMood.Bad => _assets!.BadMouth ?? _assets.NeutralMouth,
        _ => _assets!.NeutralMouth
    };

    private DecodedFrmAnimation? PickIdleFidget(CameronHeadMood mood)
    {
        DecodedFrmAnimation? f1 = mood switch
        {
            CameronHeadMood.Good => _assets!.GoodFidget1 ?? _assets.NeutralFidget1,
            CameronHeadMood.Bad => _assets!.BadFidget1 ?? _assets.NeutralFidget1,
            _ => _assets!.NeutralFidget1
        };
        DecodedFrmAnimation? f2 = mood switch
        {
            CameronHeadMood.Good => _assets!.GoodFidget2 ?? _assets.NeutralFidget2,
            CameronHeadMood.Bad => _assets!.BadFidget2 ?? _assets.NeutralFidget2,
            _ => _assets!.NeutralFidget2
        };
        return Random.Shared.Next(2) == 0 ? (f1 ?? f2) : (f2 ?? f1);
    }

    private static double NextFidgetWait() => 4.0 + Random.Shared.NextDouble() * 3.0;

    private ImageTexture GetOrBuildTexture(DecodedFrmAnimation anim, int index, DecodedFrmFrame frame)
    {
        if (_frameTextures.TryGetValue((anim, index), out ImageTexture? cached))
            return cached;
        ImageTexture tex = BuildTexture(frame);
        _frameTextures[(anim, index)] = tex;
        return tex;
    }

    private static ImageTexture BuildTexture(DecodedFrmFrame frame)
    {
        using var image = Image.CreateFromData(frame.Width, frame.Height, false, Image.Format.Rgba8, frame.Rgba);
        return ImageTexture.CreateFromImage(image);
    }

    private void ClearTextures()
    {
        foreach (ImageTexture tex in _frameTextures.Values) tex.Dispose();
        _frameTextures.Clear();
        _backgroundTexture?.Dispose();
        _backgroundTexture = null;
    }

    public override void _ExitTree() => ClearTextures();
}
