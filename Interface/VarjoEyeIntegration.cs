using System;
using System.Diagnostics;
using Elements.Core;
using FrooxEngine;
using HarmonyLib;
using ResoniteModLoader;

namespace ResoniteVarjoEye;

public class VarjoEyeIntegration : ResoniteMod
{
	[AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<bool> useLegacyBlinkDetection = new ModConfigurationKey<bool>("using_blink_detection", "Use Legacy Blink Detection", () => false);

	[AutoRegisterConfigKey]
    public readonly static ModConfigurationKey<bool> blinkSmoothing = new ModConfigurationKey<bool>("using_blink_smoothing", "Use Blink Smoothing", () => true);

    [AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<bool> useLegacyPupilDilation = new ModConfigurationKey<bool>("use_Legacy_Pupil_Dilation", "Use Legacy Pupil Dilation", () => false);

    [AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<float> userPupilScale = new ModConfigurationKey<float>("pupil_Dilaiton_Scale", "Pupil Dilation Scale. Used to correct legacy Varjo Companion readings", () => 0.008f);

    [AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<float> blinkSpeed = new ModConfigurationKey<float>("blink_Speed", "Blink Speed", () => 10.0f);

    [AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<float> middleStateSpeedMultiplier = new ModConfigurationKey<float>("middle_State_Speed_Multiplier", "Middle State Speed Multiplier", () => 0.025f);

    [AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<float> blinkDetectionMultiplier = new ModConfigurationKey<float>("blink_Detection_Multiplier", "Blink Detection Multiplier", () => 2.0f);

    [AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<float> fullOpenState = new ModConfigurationKey<float>("full_Open_State", "Fully Open State", () => 1.0f);

    [AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<float> halfOpenState = new ModConfigurationKey<float>("half_Open_State", "Half Open State", () => 0.5f);

    [AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<float> quarterOpenState = new ModConfigurationKey<float>("quarter_Open_State", "Quarter Open State", () => 0.25f);

    [AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<float> closedState = new ModConfigurationKey<float>("closed_State", "Eye Closed State", () => 0.0f);

	[AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<float> minPupilSize = new ModConfigurationKey<float>("min_Pupil_Size", "Minimum Pupil Size", () => 0.003f);

	[AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<float> closeRate = new ModConfigurationKey<float>("blink_Close_Rate", "Eye closing speed (exponential rate per second). Higher closes blinks faster.", () => 30.0f);

	[AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<float> openRate = new ModConfigurationKey<float>("blink_Open_Rate", "Eye reopening speed (exponential rate per second). Lower reopens more gradually.", () => 12.0f);

	[AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<float> closedOpennessThreshold = new ModConfigurationKey<float>("blink_Closed_Threshold", "SDK openness below this counts as the eye being closed, even if tracking status says otherwise.", () => 0.08f);

	[AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<int> closeFrames = new ModConfigurationKey<int>("blink_Close_Frames", "Consecutive bad frames required before an eye closes. Partial lids stay open through single-frame tracking dropouts.", () => 3);

	[AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<float> winkOpennessMargin = new ModConfigurationKey<float>("blink_Wink_Margin", "Openness band above the closed threshold where an eye reads as borderline. When both eyes sit in this band together the readings are treated as a squint artifact; one eye alone in the band is a wink and closes.", () => 0.15f);

	[AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<int> reopenFrames = new ModConfigurationKey<int>("blink_Reopen_Frames", "Consecutive good tracking frames required before a closed eye may reopen. Debounces auto-recalibration glitches.", () => 2);

	[AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<float> divergenceThresholdDeg = new ModConfigurationKey<float>("gaze_Divergence_Threshold_Deg", "When both eyes report good tracking but disagree by more than this, the worse eye is treated as a tracking error and mirrors the other eye.", () => 8.0f);

	[AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<int> divergenceFrames = new ModConfigurationKey<int>("gaze_Divergence_Frames", "Consecutive divergent frames before the mirroring kicks in. Real vergence ramps up over several frames.", () => 3);

	[AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<float> convergenceToleranceDeg = new ModConfigurationKey<float>("gaze_Convergence_Tolerance_Deg", "How far an eye may deviate from the SDK's combined gaze before it counts as deviant. Crossing eyes stay symmetric about the combined gaze and are accepted; only a single eye beyond this tolerance is mirrored.", () => 12.0f);

	[AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<float> gazeStabilityThreshold = new ModConfigurationKey<float>("gaze_Stability_Threshold", "Minimum SDK stability (0..1) for an eye or the combined gaze to count as stable. Stable eyes get the raw faithful direction and focus distance updates; unstable eyes are smoothed instead.", () => 0.75f);

	[AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<float> gazeUnstableSmoothRate = new ModConfigurationKey<float>("gaze_Unstable_Smooth_Rate", "Exponential rate per second applied to an unstable eye's direction while tracking degrades. Assumed frames interpolate toward the raw ray; good tracking snaps back to raw immediately.", () => 8.0f);

	[AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<float> pupilJitterThreshold = new ModConfigurationKey<float>("pupil_Jitter_Threshold", "Single-frame pupil jumps larger than this (mm) are tracker noise and get rejected in favor of the previous value.", () => 0.8f);

	[AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<float> originJitterThreshold = new ModConfigurationKey<float>("origin_Jitter_Threshold", "Single-frame gaze origin jumps larger than this (mm) are tracker noise and get rejected in favor of the previous value.", () => 25.0f);

	[AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<float> focusJitterThreshold = new ModConfigurationKey<float>("focus_Jitter_Threshold", "Focus distance jumps larger than this (meters) in one frame are rejected; focus distance changes gradually in real life.", () => 0.5f);

	[AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<bool> widenFromOpenness = new ModConfigurationKey<bool>("widen_From_Openness", "Drive the avatar Widen shape from openness deviations above a resting baseline.", () => true);

	[AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<float> widenRange = new ModConfigurationKey<float>("widen_Range", "Openness deviation above the resting baseline that maps to full Widen.", () => 0.35f);

	[AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<bool> squeezeFromOpenness = new ModConfigurationKey<bool>("squeeze_From_Openness", "Drive the avatar Squeeze shape from openness deviations below a resting baseline (squinting).", () => true);

	[AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<float> squeezeRange = new ModConfigurationKey<float>("squeeze_Range", "Openness deviation below the resting baseline that maps to full Squeeze.", () => 0.35f);

	[AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<float> shapeBaselineAdaptRate = new ModConfigurationKey<float>("shape_Baseline_Adapt_Rate", "Rate per second at which the resting-openness shape baseline adapts while openness stays inside the hold deadband.", () => 0.5f);

	[AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<float> shapeHoldDeadband = new ModConfigurationKey<float>("shape_Hold_Deadband", "Openness deviation from the baseline inside which it keeps adapting. Outside this (sustained squint or widen) the baseline freezes so the held shape persists.", () => 0.05f);

	public static ModConfiguration config;
	private static VarjoNativeInterface tracker;



	public override string Name => "VarjoEyeIntegration";
	public override string Author => "dfgHiatus + Wolf Seisenbacher";
	public override string Version => "2.1.0";
	public override string Link => "https://github.com/Wolf-Seisenbacher/ResoniteVarjoEyeTracking";

	public override void OnEngineInit()
	{
		config = GetConfiguration();
		tracker = new VarjoNativeInterface();

		if (!tracker.Initialize())
        {
			Error("Varjo eye tracking will be unavailable for this session.");
			return;
        }

        Engine.Current.OnReady += () =>
            Engine.Current.InputInterface.RegisterInputDriver(new VarjoEyeInputDevice());
        Engine.Current.OnShutdown += () => tracker.Teardown();
        Debug($"Initializing {tracker.GetName()} Varjo module");
    }

	public class VarjoEyeInputDevice : IInputDriver
	{	
		public Eyes eyes;
		public int UpdateOrder => 100;

		private readonly Stopwatch _clock = Stopwatch.StartNew();

		private float _leftOpen = 1.0f;
		private float _rightOpen = 1.0f;

		private bool _previouslyClosedRight = false;
		private bool _previouslyClosedLeft = false;

		private float _leftEyeBlinkMultiplier = 1.0f;
		private float _rightEyeBlinkMultiplier = 1.0f;

		// Blink state machine (non-legacy path)
		private bool _leftClosed;
		private bool _rightClosed;
		private int _leftGoodFrames;
		private int _rightGoodFrames;
		private int _leftBadFrames;
		private int _rightBadFrames;

		// Gaze output, held across frames when tracking degrades
		private float3 _leftDir = float3.Forward;
		private float3 _rightDir = float3.Forward;
		private float3 _combinedDir = float3.Forward;
		private float3 _leftOrigin;
		private float3 _rightOrigin;
		private float3 _combinedOrigin;

		// Last emitted output, re-applied verbatim when the tracker stalls or
		// goes invalid, so a mirrored frame is not undone by the next hold.
		private float3 _outLeftDir = float3.Forward;
		private float3 _outRightDir = float3.Forward;
		private float3 _outCombinedDir = float3.Forward;
		private float3 _outLeftOrigin;
		private float3 _outRightOrigin;
		private float3 _outCombinedOrigin;

		// Previous-frame values used to reject single-frame spikes
		private float _lastLeftPupilMm = -1f;
		private float _lastRightPupilMm = -1f;
		private float3 _lastLeftOrigin;
		private float3 _lastRightOrigin;
		private bool _leftOriginInit;
		private bool _rightOriginInit;
		private double _lastFocusDistance = -1.0;

		// Consecutive frames where both eyes track but disagree beyond the threshold
		private int _divergentFrames;

		// Resting-openness baselines for the Widen/Squeeze shape mapping
		private float _leftShapeBaseline = -1f;
		private float _rightShapeBaseline = -1f;

		// Last good values, re-applied when the SDK stops delivering fresh frames
		private float _lastLeftPupil;
		private float _lastRightPupil;
		private float _lastLeftWiden;
		private float _lastRightWiden;
		private float _lastLeftSqueeze;
		private float _lastRightSqueeze;

		public void CollectDeviceInfos(DataTreeList list)
		{
			DataTreeDictionary dataTreeDictionary = new DataTreeDictionary();
			dataTreeDictionary.Add("Name", "Varjo Eye Tracking");
			dataTreeDictionary.Add("Type", "Eye Tracking");
			dataTreeDictionary.Add("Model", "Varjo HMD");
			list.Add(dataTreeDictionary);
		}

		public void RegisterInputs(InputInterface inputInterface)
		{
			eyes = new Eyes(inputInterface, "Varjo Eye Tracking", true);
		}

		public void UpdateInputs(float deltaTime)
		{
			// Updating this on the main thread isn't the optimal idea.
			// But giving it its own thread messes around with things for some reason. So here it lies
			tracker.Update();

			eyes.Timestamp = _clock.Elapsed.TotalSeconds;
			eyes.IsEyeTrackingActive = Engine.Current.InputInterface.VR_Active;

			var gazeData = tracker.GetGazeData();
			var eyeData = tracker.GetEyeMeasurements();

			// Varjo Base stalled and the SDK is repeating the previous frame, or
			// the headset reports no eyes at all. Hold the whole rig at its last
			// output instead of processing stale data.
			if (!tracker.HasFreshData || gazeData.status == GazeStatus.Invalid)
			{
				HoldEyes();
				return;
			}

			// Adjust means the tracker is calibrating, including Varjo's automatic
			// one-dot recalibration. Keep the eyes closed so they don't snap open
			// mid-calibration.
			bool calibrating = gazeData.status == GazeStatus.Adjust;

			// Pupil diameter is handled in millimeters and converted to meters at
			// the end, so the jitter check compares like with like.
			float leftPupilMm = config.GetValue(useLegacyPupilDilation) ?
				(float)(gazeData.leftPupilSize * config.GetValue(userPupilScale) * 1000f) :
				eyeData.leftPupilDiameterInMM;
			float rightPupilMm = config.GetValue(useLegacyPupilDilation) ?
				(float)(gazeData.rightPupilSize * config.GetValue(userPupilScale) * 1000f) :
				eyeData.rightPupilDiameterInMM;

			// A NaN pupil holds the previous valid reading; the guard stays
			// armed so the next good frame compares against a real baseline.
			if (float.IsNaN(leftPupilMm) && _lastLeftPupilMm >= 0f)
				leftPupilMm = _lastLeftPupilMm;
			if (float.IsNaN(rightPupilMm) && _lastRightPupilMm >= 0f)
				rightPupilMm = _lastRightPupilMm;

			// A pupil can't physically change by more than a fraction of a mm in
			// one frame; anything larger is a misread and gets rejected.
			float pupilJitter = MathX.Max(0f, config.GetValue(pupilJitterThreshold));
			if (_lastLeftPupilMm >= 0f && MathF.Abs(leftPupilMm - _lastLeftPupilMm) > pupilJitter)
				leftPupilMm = _lastLeftPupilMm;
			if (_lastRightPupilMm >= 0f && MathF.Abs(rightPupilMm - _lastRightPupilMm) > pupilJitter)
				rightPupilMm = _lastRightPupilMm;
			if (!float.IsNaN(leftPupilMm))
				_lastLeftPupilMm = leftPupilMm;
			if (!float.IsNaN(rightPupilMm))
				_lastRightPupilMm = rightPupilMm;

			float leftPupil = leftPupilMm * 0.001f;
			float rightPupil = rightPupilMm * 0.001f;

			// Only Tracked/Compensated count as usable. Visible means the eye is
			// seen but not reliably tracked (mid-saccade or blink), so its
			// direction is held and it reports as untracked.
			bool leftTracked = !calibrating &&
				(gazeData.leftStatus == GazeEyeStatus.Tracked || gazeData.leftStatus == GazeEyeStatus.Compensated);
			bool rightTracked = !calibrating &&
				(gazeData.rightStatus == GazeEyeStatus.Tracked || gazeData.rightStatus == GazeEyeStatus.Compensated);

			float closedThreshold = MathX.Max(0f, config.GetValue(closedOpennessThreshold));
			float winkMargin = MathX.Max(0f, config.GetValue(winkOpennessMargin));
			float winkThreshold = closedThreshold + winkMargin;
			int closeFrameCount = MathX.Max(1, config.GetValue(closeFrames));
			int reopenFrameCount = MathX.Max(1, config.GetValue(reopenFrames));

			// Closure is driven by physical lid openness, not tracking status.
			// When one eye loses tracking at an extreme angle, its openness
			// reading is unreliable; it copies the good partner eye's openness
			// so tracking loss cannot close or mis-close it. Compensated eyes
			// stay compromised but tracked and use their own reading.
			// A NaN openness (bad frame) sanitizes to closed before any state
			// comparison, smoothing target or clamp.
			float leftOpenness = float.IsNaN(eyeData.leftEyeOpenness) ? 0f : MathX.Clamp01(eyeData.leftEyeOpenness);
			float rightOpenness = float.IsNaN(eyeData.rightEyeOpenness) ? 0f : MathX.Clamp01(eyeData.rightEyeOpenness);
			if (!leftTracked && rightTracked)
				leftOpenness = rightOpenness;
			if (!rightTracked && leftTracked)
				rightOpenness = leftOpenness;

			// A wink closes one eye while the other stays open, and a real wink
			// keeps the open eye well above the wink threshold, so the two
			// readings stay far apart. A squint or an extreme viewing angle
			// degrades both eyes into the same borderline band; there the closed
			// reading is an artifact: the counters reset and no eye transitions
			// to closed, though an eye already closed stays closed. A real blink
			// drops both eyes below the closed threshold, which is outside the
			// band, so it closes.
			bool leftGood = leftOpenness >= winkThreshold;
			bool rightGood = rightOpenness >= winkThreshold;

			bool leftBorderline = leftOpenness >= closedThreshold && leftOpenness < winkThreshold;
			bool rightBorderline = rightOpenness >= closedThreshold && rightOpenness < winkThreshold;

			if (leftBorderline && rightBorderline)
			{
				// Both eyes in the borderline band together: artifact, no
				// transition. A squint must not close the eyes, and a closed
				// eye stays closed until the reopen path runs.
				_leftBadFrames = 0;
				_rightBadFrames = 0;
				_leftGoodFrames = 0;
				_rightGoodFrames = 0;
			}
			else
			{
				// One eye sitting in the band while its partner stays above the
				// wink threshold is a wink: the banded eye closes through the
				// normal close path instead of being rescued as an artifact.
				if (leftGood)
				{
					_leftBadFrames = 0;
					if (_leftClosed && ++_leftGoodFrames >= reopenFrameCount)
					{
						_leftClosed = false;
						_leftGoodFrames = 0;
					}
				}
				else if (leftBorderline && !_leftClosed)
				{
					_leftGoodFrames = 0;
					if (++_leftBadFrames >= closeFrameCount)
						_leftClosed = true;
				}

				if (rightGood)
				{
					_rightBadFrames = 0;
					if (_rightClosed && ++_rightGoodFrames >= reopenFrameCount)
					{
						_rightClosed = false;
						_rightGoodFrames = 0;
					}
				}
				else if (rightBorderline && !_rightClosed)
				{
					_rightGoodFrames = 0;
					if (++_rightBadFrames >= closeFrameCount)
						_rightClosed = true;
				}
			}

			// Only update the widen baselines while the eye is genuinely open, so
			// blinks don't drag the resting baseline down.
			bool leftEyeOpen = !_leftClosed && leftTracked;
			bool rightEyeOpen = !_rightClosed && rightTracked;

			if (config.GetValue(useLegacyBlinkDetection))
            {
				var leftOpen =
					gazeData.leftStatus == GazeEyeStatus.Tracked ? config.GetValue(fullOpenState) : (
					gazeData.leftStatus == GazeEyeStatus.Compensated ? config.GetValue(halfOpenState) : (
					gazeData.leftStatus == GazeEyeStatus.Visible ? config.GetValue(quarterOpenState)
					: config.GetValue(closedState))); // GazeEyeStatus.Invalid

				var rightOpen =
					gazeData.rightStatus == GazeEyeStatus.Tracked ? config.GetValue(fullOpenState) : (
					gazeData.rightStatus == GazeEyeStatus.Compensated ? config.GetValue(halfOpenState) : (
					gazeData.rightStatus == GazeEyeStatus.Visible ? config.GetValue(quarterOpenState)
					: config.GetValue(closedState))); // GazeEyeStatus.Invalid

				if (config.GetValue(blinkSmoothing))
				{
					// The multiplier speeds up closure right after an eye was
					// closed, then decays back to 1 while the eye is in a middle
					// state. It is capped so a long closure can't make closure
					// instant.
					const float maxBlinkMultiplier = 8.0f;

					if (_previouslyClosedLeft && gazeData.leftStatus == GazeEyeStatus.Invalid)
					{
						_leftEyeBlinkMultiplier = MathX.Min(maxBlinkMultiplier, _leftEyeBlinkMultiplier + config.GetValue(blinkDetectionMultiplier));
					}
					else if (gazeData.leftStatus == GazeEyeStatus.Compensated || gazeData.leftStatus == GazeEyeStatus.Visible)
					{
						_leftEyeBlinkMultiplier = MathX.Max(1.0f, _leftEyeBlinkMultiplier - 1.0f);
					}
					else
					{
						_leftEyeBlinkMultiplier = 1.0f;
					}

					if (_previouslyClosedRight && gazeData.rightStatus == GazeEyeStatus.Invalid)
					{
						_rightEyeBlinkMultiplier = MathX.Min(maxBlinkMultiplier, _rightEyeBlinkMultiplier + config.GetValue(blinkDetectionMultiplier));
					}
					else if (gazeData.rightStatus == GazeEyeStatus.Compensated || gazeData.rightStatus == GazeEyeStatus.Visible)
					{
						_rightEyeBlinkMultiplier = MathX.Max(1.0f, _rightEyeBlinkMultiplier - 1.0f);
					}
					else
					{
						_rightEyeBlinkMultiplier = 1.0f;
					}

					_previouslyClosedLeft = gazeData.leftStatus == GazeEyeStatus.Invalid;
					_previouslyClosedRight = gazeData.rightStatus == GazeEyeStatus.Invalid;
				}

				// Exponential smoothing: the multiplier can push the rate past 1.0,
				// and a lerp would overshoot the target there. This can't overshoot.
				_leftOpen = Smooth(_leftOpen, leftOpen, config.GetValue(blinkSpeed) * _leftEyeBlinkMultiplier, deltaTime);
				_rightOpen = Smooth(_rightOpen, rightOpen, config.GetValue(blinkSpeed) * _rightEyeBlinkMultiplier, deltaTime);
			}
			else
			{
				if (_leftClosed)
					_leftOpen = Smooth(_leftOpen, 0f, config.GetValue(closeRate), deltaTime);
				else
					_leftOpen = Smooth(_leftOpen, leftOpenness, config.GetValue(openRate), deltaTime);

				if (_rightClosed)
					_rightOpen = Smooth(_rightOpen, 0f, config.GetValue(closeRate), deltaTime);
				else
					_rightOpen = Smooth(_rightOpen, rightOpenness, config.GetValue(openRate), deltaTime);
			}

			// Both eyes moving together is a real saccade and gets followed raw.
			// When both eyes track but disagree beyond the threshold for several
			// consecutive frames, one of them is misreporting (squints degrade
			// tracking), so the eye further from the SDK's combined gaze mirrors
			// the other instead of jittering on its own.
			float3 leftRaw = ToFloat3(gazeData.leftEye.forward);
			float3 rightRaw = ToFloat3(gazeData.rightEye.forward);

			// Both eyes deviating about the combined gaze together is binocular
			// convergence (crossing) and is accepted raw. Only an asymmetric
			// deviation — exactly one eye beyond the convergence tolerance while
			// its partner stays inside — sustained for the configured frame
			// count, is a tracking error worth mirroring.
			if (leftTracked && rightTracked)
			{
				float3 combinedRaw = NormalizeSafe(ToFloat3(gazeData.gaze.forward), _combinedDir);
				float tolerance = MathX.Max(0f, config.GetValue(convergenceToleranceDeg)) * (MathF.PI / 180f);
				bool leftDeviant = AngleBetween(leftRaw, combinedRaw) > tolerance;
				bool rightDeviant = AngleBetween(rightRaw, combinedRaw) > tolerance;

				if (leftDeviant != rightDeviant)
					_divergentFrames++;
				else
					_divergentFrames = 0;
			}
			else
			{
				_divergentFrames = 0;
			}

			// The eye barely moves inside the socket; an origin jump of several
			// centimeters in one frame is a misread, not a real move. The first
			// tracked frame seeds the baseline, since there is nothing to
			// compare against yet. A stable eye gets its raw faithful direction
			// directly; an unstable eye (untracked, or stability below the
			// threshold) is exponentially smoothed toward the raw ray so it
			// never jitters or interpolates during good tracking.
			float originJitter = MathX.Max(0f, config.GetValue(originJitterThreshold)) * 0.001f;
			float stabilityThreshold = MathX.Clamp(config.GetValue(gazeStabilityThreshold), 0f, 1f);
			float smoothRate = MathX.Max(0f, config.GetValue(gazeUnstableSmoothRate));

			bool leftStable = !calibrating &&
				gazeData.leftStatus == GazeEyeStatus.Tracked &&
				gazeData.stability >= stabilityThreshold;
			bool rightStable = !calibrating &&
				gazeData.rightStatus == GazeEyeStatus.Tracked &&
				gazeData.stability >= stabilityThreshold;

			if (leftTracked)
			{
				float3 leftOrigin = ToFloat3(gazeData.leftEye.origin);
				if (!_leftOriginInit)
				{
					_leftOriginInit = true;
					_lastLeftOrigin = leftOrigin;
				}
				else if ((leftOrigin - _lastLeftOrigin).Magnitude > originJitter)
				{
					leftOrigin = _lastLeftOrigin;
				}
				_lastLeftOrigin = leftOrigin;

				float3 leftRawNormalized = NormalizeSafe(leftRaw, _leftDir);
				if (leftStable)
					_leftDir = leftRawNormalized;
				else
					_leftDir = NormalizeSafe(Vector3.Lerp(_leftDir, leftRawNormalized, SmoothFactor(smoothRate, deltaTime)), _leftDir);
				_leftOrigin = leftOrigin;
			}

			if (rightTracked)
			{
				float3 rightOrigin = ToFloat3(gazeData.rightEye.origin);
				if (!_rightOriginInit)
				{
					_rightOriginInit = true;
					_lastRightOrigin = rightOrigin;
				}
				else if ((rightOrigin - _lastRightOrigin).Magnitude > originJitter)
				{
					rightOrigin = _lastRightOrigin;
				}
				_lastRightOrigin = rightOrigin;

				float3 rightRawNormalized = NormalizeSafe(rightRaw, _rightDir);
				if (rightStable)
					_rightDir = rightRawNormalized;
				else
					_rightDir = NormalizeSafe(Vector3.Lerp(_rightDir, rightRawNormalized, SmoothFactor(smoothRate, deltaTime)), _rightDir);
				_rightOrigin = rightOrigin;
			}

			// If exactly one eye has usable tracking, the other copies its
			// direction, origin, pupil, openness and shapes so a dropped eye
			// never drifts, vibrates or closes on its own. A physically closed
			// (wink/blink) eye keeps its own closure instead of being overwritten
			// with the good eye's open data. If both eyes drop, each holds its
			// last direction.
			bool leftMirror = leftTracked != rightTracked && rightTracked && !_leftClosed;
			bool rightMirror = leftTracked != rightTracked && leftTracked && !_rightClosed;

			float3 leftOutDir = leftMirror ? _rightDir : _leftDir;
			float3 rightOutDir = rightMirror ? _leftDir : _rightDir;
			float3 leftOutOrigin = leftMirror ? _rightOrigin : _leftOrigin;
			float3 rightOutOrigin = rightMirror ? _leftOrigin : _rightOrigin;
			float leftOutPupil = leftMirror ? rightPupil : leftPupil;
			float rightOutPupil = rightMirror ? leftPupil : rightPupil;
			float leftOutOpen = leftMirror ? _rightOpen : _leftOpen;
			float rightOutOpen = rightMirror ? _leftOpen : _rightOpen;

			// Visible means the eye is seen but not reliably tracked, so it
			// reports as untracked rather than claiming tracking it doesn't have.
			bool leftStatus = gazeData.leftStatus == GazeEyeStatus.Compensated ||
			                  gazeData.leftStatus == GazeEyeStatus.Tracked;

			bool rightStatus = gazeData.rightStatus == GazeEyeStatus.Compensated ||
			                   gazeData.rightStatus == GazeEyeStatus.Tracked;

			// A mirrored open eye actually receives the good eye's data, so it
			// reports tracking; a closed eye keeps its closure and untracked
			// status.
			bool leftEffective = (leftStatus || leftMirror) && !calibrating;
			bool rightEffective = (rightStatus || rightMirror) && !calibrating;

			ComputeShapes(leftOpenness, ref _leftShapeBaseline, deltaTime, leftEyeOpen, closedThreshold, out float leftWiden, out float leftSqueeze);
			ComputeShapes(rightOpenness, ref _rightShapeBaseline, deltaTime, rightEyeOpen, closedThreshold, out float rightWiden, out float rightSqueeze);

			if (_divergentFrames >= MathX.Max(1, config.GetValue(divergenceFrames)))
			{
				// Mirror whichever eye sits further from the SDK's combined
				// gaze. The mirrored eye takes the steady eye's current-frame
				// direction, origin, pupil, openness and shapes, so there is no
				// frame of lag and the pair reads as converged instead of
				// crossing.
				float3 combinedRaw = NormalizeSafe(ToFloat3(gazeData.gaze.forward), _combinedDir);
				if (AngleBetween(leftRaw, combinedRaw) >= AngleBetween(rightRaw, combinedRaw))
				{
					leftOutDir = _rightDir;
					leftOutOrigin = _rightOrigin;
					leftOutPupil = rightPupil;
					leftOutOpen = _rightOpen;
					leftWiden = rightWiden;
					leftSqueeze = rightSqueeze;
				}
				else
				{
					rightOutDir = _leftDir;
					rightOutOrigin = _leftOrigin;
					rightOutPupil = leftPupil;
					rightOutOpen = _leftOpen;
					rightWiden = leftWiden;
					rightSqueeze = leftSqueeze;
				}
			}

			_lastLeftPupil = leftOutPupil;
			_lastRightPupil = rightOutPupil;
			_lastLeftWiden = leftWiden;
			_lastRightWiden = rightWiden;
			_lastLeftSqueeze = leftSqueeze;
			_lastRightSqueeze = rightSqueeze;

			_outLeftDir = leftOutDir;
			_outRightDir = rightOutDir;
			_outLeftOrigin = leftOutOrigin;
			_outRightOrigin = rightOutOrigin;

			UpdateEye(leftOutDir, leftOutOrigin, leftEffective, leftOutPupil, leftOutOpen, leftWiden, leftSqueeze, eyes.LeftEye);
			UpdateEye(rightOutDir, rightOutOrigin, rightEffective, rightOutPupil, rightOutOpen, rightWiden, rightSqueeze, eyes.RightEye);

			bool combinedStatus = gazeData.status == GazeStatus.Valid && !calibrating;
			float combinedPupil = MathX.Average(leftOutPupil, rightOutPupil);
			float combinedWiden = MathX.Average(leftWiden, rightWiden);
			float combinedSqueeze = MathX.Average(leftSqueeze, rightSqueeze);
			float combinedOpen = MathX.Average(eyes.LeftEye.Openness, eyes.RightEye.Openness);

			if (combinedStatus)
			{
				_combinedDir = NormalizeSafe(ToFloat3(gazeData.gaze.forward), _combinedDir);
				_combinedOrigin = ToFloat3(gazeData.gaze.origin);
			}

			_outCombinedDir = _combinedDir;
			_outCombinedOrigin = _combinedOrigin;

			UpdateEye(_combinedDir, _combinedOrigin, combinedStatus, combinedPupil, combinedOpen, combinedWiden, combinedSqueeze, eyes.CombinedEye);

			// Yes, I am aware convergence distance and focus distance are NOT the same thing.
			if (combinedStatus && gazeData.stability >= stabilityThreshold && gazeData.focusDistance > 0.0)
			{
				// Focus distance drifts as the scene changes; a half-meter jump in
				// one frame is a misread, so hold the previous value.
				float focus = (float)gazeData.focusDistance;
				if (_lastFocusDistance >= 0f && MathF.Abs(focus - (float)_lastFocusDistance) > config.GetValue(focusJitterThreshold))
					focus = (float)_lastFocusDistance;
				_lastFocusDistance = focus;
				eyes.ConvergenceDistance = focus;
			}

			eyes.FinishUpdate();
		}

		private void HoldEyes()
		{
			// Freeze openness, direction and pupil at their last emitted values
			// so the avatar holds its pose instead of snapping to garbage or
			// closing. Mirrored output is held too, not the raw per-eye values.
			UpdateEye(_outLeftDir, _outLeftOrigin, eyes.LeftEye.IsTracking, _lastLeftPupil, _leftOpen, _lastLeftWiden, _lastLeftSqueeze, eyes.LeftEye);
			UpdateEye(_outRightDir, _outRightOrigin, eyes.RightEye.IsTracking, _lastRightPupil, _rightOpen, _lastRightWiden, _lastRightSqueeze, eyes.RightEye);
			UpdateEye(_outCombinedDir, _outCombinedOrigin, eyes.CombinedEye.IsTracking, MathX.Average(_lastLeftPupil, _lastRightPupil), MathX.Average(_leftOpen, _rightOpen), MathX.Average(_lastLeftWiden, _lastRightWiden), MathX.Average(_lastLeftSqueeze, _lastRightSqueeze), eyes.CombinedEye);
			eyes.FinishUpdate();
		}

		private static float3 ToFloat3(Vector v) => new float3((float)v.x, (float)v.y, (float)v.z);

		// Normalize, falling back to the previous direction when the vector is
		// degenerate so a zero-length input never produces NaN.
		private static float3 NormalizeSafe(float3 v, float3 fallback)
		{
			float length = v.Magnitude;
			return length > 1e-6f ? v / length : fallback.Normalized;
		}

		// Exponential smoothing, frame-rate independent. The blend factor never
		// exceeds 1, so the value never overshoots the target.
		private static float Smooth(float current, float target, float rate, float deltaTime)
		{
			float t = SmoothFactor(rate, deltaTime);
			return current + (target - current) * t;
		}

		private static float SmoothFactor(float rate, float deltaTime)
		{
			if (rate <= 0f || deltaTime <= 0f)
				return 0f;
			return 1f - MathF.Exp(-rate * deltaTime);
		}

		// Angle between two directions. Inputs are normalized here so a
		// non-unit vector can't push the dot product outside [-1, 1].
		private static float AngleBetween(float3 a, float3 b)
		{
			float3 an = NormalizeSafe(a, float3.Forward);
			float3 bn = NormalizeSafe(b, float3.Forward);
			float dot = an.x * bn.x + an.y * bn.y + an.z * bn.z;
			return MathX.Acos(MathX.Clamp(dot, -1f, 1f));
		}

		// Shapes are signed deviations from a resting-openness baseline: Widen
		// for openness above it, Squeeze for openness below it. The baseline
		// only initializes from an open-eye reading, so a closed first frame
		// can't seed it at zero.
		private void ComputeShapes(float openness, ref float baseline, float deltaTime, bool trackBaseline, float closedThreshold, out float widen, out float squeeze)
		{
			widen = 0f;
			squeeze = 0f;
			openness = float.IsNaN(openness) ? 0f : MathX.Clamp01(openness);

			if (baseline < 0f)
			{
				// Defer until the eye is genuinely open.
				if (!trackBaseline || openness < closedThreshold)
					return;
				baseline = openness;
			}

			// The baseline only adapts while the eye stays inside the deadband;
			// a sustained squint or widen freezes it so the held shape persists.
			float deadband = MathX.Max(0f, config.GetValue(shapeHoldDeadband));
			if (trackBaseline && MathF.Abs(openness - baseline) <= deadband)
				baseline += (openness - baseline) * SmoothFactor(MathX.Max(0f, config.GetValue(shapeBaselineAdaptRate)), deltaTime);

			if (!config.GetValue(widenFromOpenness) && !config.GetValue(squeezeFromOpenness))
				return;

			if (openness < closedThreshold)
				return;

			if (config.GetValue(widenFromOpenness))
				widen = MathX.Clamp01((openness - baseline) / Math.Max(0.01f, config.GetValue(widenRange)));
			if (config.GetValue(squeezeFromOpenness))
				squeeze = MathX.Clamp01((baseline - openness) / Math.Max(0.01f, config.GetValue(squeezeRange)));
		}

		private void UpdateEye(float3 direction, float3 origin, bool status, float pupilSize, float openness, float widen, float squeeze, Eye eye)
		{
			eye.IsDeviceActive = Engine.Current.InputInterface.VR_Active;
			eye.IsTracking = status;

			if (eye.IsTracking)
			{
				eye.UpdateWithDirection(NormalizeSafe(direction, float3.Forward));
				eye.RawPosition = origin;
				float min = MathX.Max(0f, config.GetValue(minPupilSize));
				eye.PupilDiameter = float.IsNaN(pupilSize) ? min : MathX.Clamp(pupilSize, min, float.MaxValue);
			}

			eye.Openness = openness;
			eye.Widen = widen;
			eye.Squeeze = squeeze;
			eye.Frown = 0f;
		}
	}
}