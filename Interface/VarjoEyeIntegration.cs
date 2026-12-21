using System;
using System.Diagnostics;
using Elements.Core;
using FrooxEngine;
using ResoniteModLoader;

namespace ResoniteVarjoEye;

public class VarjoEyeIntegration : ResoniteMod
{
	[AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<float> minPupilSize = new ModConfigurationKey<float>("min_Pupil_Size", "Minimum pupil diameter emitted for a tracked eye, in meters. NaN pupil readings fall back to this.", () => 0.003f);

	[AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<bool> useLegacyPupilDilation = new ModConfigurationKey<bool>("use_Legacy_Pupil_Dilation", "Use the legacy Varjo Companion pupil dilation path (SDK normalized pupil size times pupil_Dilaiton_Scale) instead of raw SDK pupil diameter in millimeters converted to meters.", () => false);

	[AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<float> userPupilScale = new ModConfigurationKey<float>("pupil_Dilaiton_Scale", "Legacy Varjo Companion pupil dilation scale.", () => 0.008f);

	[AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<float> blinkSpeed = new ModConfigurationKey<float>("blink_Speed", "Speed of the Lerp-smoothed blink closure while an eye's tracking status is Invalid or the tracker is calibrating. Higher closes blinks faster.", () => 10.0f);

	[AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<float> blinkDetectionMultiplier = new ModConfigurationKey<float>("blink_Detection_Multiplier", "Scales the blink closure speed; the blend factor stays clamped so closure cannot overshoot past fully closed.", () => 2.0f);

	[AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<float> closedOpennessThreshold = new ModConfigurationKey<float>("blink_Closed_Threshold", "SDK openness below this counts as closed for shape gating and resting-baseline seeding.", () => 0.08f);

	[AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<int> divergenceFrames = new ModConfigurationKey<int>("gaze_Divergence_Frames", "Consecutive frames where a deviant eye moves independently (per-frame angular change above gaze_Independent_Rate_Deg while the partner stays nearly still) before that eye mirrors the steady partner's raw direction, origin, openness and shapes.", () => 3);

	[AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<float> convergenceToleranceDeg = new ModConfigurationKey<float>("gaze_Convergence_Tolerance_Deg", "How far an eye may deviate from the SDK's combined gaze before it counts as deviant. Crossing eyes stay symmetric about the combined gaze and get raw data with no smoothing; only independently moving deviant eyes beyond this tolerance are mirrored, sustained for gaze_Divergence_Frames. Static asymmetric offsets (strabismus, phoria) that do not move independently are never mirrored.", () => 12.0f);

	[AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<float> independentRateDeg = new ModConfigurationKey<float>("gaze_Independent_Rate_Deg", "Per-frame angular change (degrees) a single eye must exceed, while the partner stays below gaze_Independent_Partner_Fraction of this rate, for its deviation from the combined gaze to count as an independent tracking error worth mirroring. Human full-speed saccades at 200Hz stay under this rate.", () => 12.0f);

	[AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<float> independentPartnerFraction = new ModConfigurationKey<float>("gaze_Independent_Partner_Fraction", "Fraction of gaze_Independent_Rate_Deg the partner eye's per-frame angular change must stay below for the other eye's movement to count as independent. Keeps in-sync saccades, crossing and phoria raw.", () => 0.5f);

	[AutoRegisterConfigKey]
	public readonly static ModConfigurationKey<float> originJitterThreshold = new ModConfigurationKey<float>("origin_Jitter_Threshold", "Single-frame gaze origin jumps larger than this (mm) are tracker noise and get rejected in favor of the previous value. Directions and openness are never smoothed.", () => 25.0f);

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

		private float3 _lastLeftOrigin;
		private float3 _lastRightOrigin;
		private bool _leftOriginInit;
		private bool _rightOriginInit;
		// Consecutive frames where exactly one eye deviates beyond the convergence tolerance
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

			float leftPupilMm = eyeData.leftPupilDiameterInMM;
			float rightPupilMm = eyeData.rightPupilDiameterInMM;

			// Legacy Varjo Companion path scales the SDK's normalized pupil sizes;
			// the raw path maps each eye's SDK millimeter reading through mm to m.
			bool legacyPupil = config.GetValue(useLegacyPupilDilation);
			float leftPupil = legacyPupil
				? (float)(gazeData.leftPupilSize * config.GetValue(userPupilScale))
				: leftPupilMm * 0.001f;
			float rightPupil = legacyPupil
				? (float)(gazeData.rightPupilSize * config.GetValue(userPupilScale))
				: rightPupilMm * 0.001f;

			// Tracked/Compensated count as usable. A lone Visible eye is seen but
			// not reliably tracked; a Visible pair moving in sync is treated as
			// raw in-sync eye movement (bothVisibleDir below).
			bool leftTracked = !calibrating &&
				(gazeData.leftStatus == GazeEyeStatus.Tracked || gazeData.leftStatus == GazeEyeStatus.Compensated);
			bool rightTracked = !calibrating &&
				(gazeData.rightStatus == GazeEyeStatus.Tracked || gazeData.rightStatus == GazeEyeStatus.Compensated);
			bool bothVisibleDir = !calibrating &&
				gazeData.leftStatus == GazeEyeStatus.Visible &&
				gazeData.rightStatus == GazeEyeStatus.Visible;

			// Closure is derived from the tracking status: an Invalid eye status
			// or an active calibration counts as closed, unless the eye's own
			// sanitized openness says the lid is physically open and its partner
			// is tracked (extreme-angle tracking loss must not close). The closed
			// path Lerp-smooths the closure so a blink isn't instant; the blend
			// factor is clamped so it cannot overshoot past 0.
			float leftOwnOpen = float.IsNaN(eyeData.leftEyeOpenness) ? 0f : MathX.Clamp01(eyeData.leftEyeOpenness);
			float rightOwnOpen = float.IsNaN(eyeData.rightEyeOpenness) ? 0f : MathX.Clamp01(eyeData.rightEyeOpenness);

			float closedThreshold = MathX.Max(0f, config.GetValue(closedOpennessThreshold));

			bool leftClosed = calibrating || (gazeData.leftStatus == GazeEyeStatus.Invalid && !(rightTracked && leftOwnOpen >= closedThreshold));
			bool rightClosed = calibrating || (gazeData.rightStatus == GazeEyeStatus.Invalid && !(leftTracked && rightOwnOpen >= closedThreshold));

			// Only let an eye adapt its shape baseline while it is genuinely open,
			// so blinks don't drag the resting baseline down.
			bool leftEyeOpen = !leftClosed && leftTracked;
			bool rightEyeOpen = !rightClosed && rightTracked;

			float blinkFactor = MathX.Clamp01(Math.Max(0f, deltaTime * config.GetValue(blinkSpeed) * MathX.Max(0f, config.GetValue(blinkDetectionMultiplier))));
			if (leftClosed)
				_leftOpen = MathX.Lerp(_leftOpen, 0f, blinkFactor);
			else
			{
				// Raw openness assigned directly, no smoothing; a NaN reading
				// holds the previous openness.
				if (!float.IsNaN(eyeData.leftEyeOpenness))
					_leftOpen = leftOwnOpen;
			}

			if (rightClosed)
				_rightOpen = MathX.Lerp(_rightOpen, 0f, blinkFactor);
			else
			{
				if (!float.IsNaN(eyeData.rightEyeOpenness))
					_rightOpen = rightOwnOpen;
			}

			// Both eyes moving together is a real saccade and gets followed raw.
			// A deviant eye whose per-frame movement is independent of its
			// nearly-still partner (squint jitter, one eye vibrating away from
			// convergence) is a tracking error worth mirroring; static asymmetric
			// offsets like strabismus or phoria have zero per-frame deltas and
			// stay raw.
			float3 leftRaw = ToFloat3(gazeData.leftEye.forward);
			float3 rightRaw = ToFloat3(gazeData.rightEye.forward);

			bool leftIndependentDev = false;
			bool rightIndependentDev = false;

			// Both eyes deviating about the combined gaze together is binocular
			// convergence (crossing) and is accepted raw. Only an asymmetric
			// deviation — exactly one eye beyond the convergence tolerance while
			// its partner stays inside — sustained for the configured frame
			// count, is a tracking error worth mirroring.
			if ((leftTracked && rightTracked) || bothVisibleDir)
			{
				float3 combinedRaw = NormalizeSafe(ToFloat3(gazeData.gaze.forward), _combinedDir);
				float tolerance = MathX.Max(0f, config.GetValue(convergenceToleranceDeg)) * (MathF.PI / 180f);
				bool leftDeviant = AngleBetween(leftRaw, combinedRaw) > tolerance;
				bool rightDeviant = AngleBetween(rightRaw, combinedRaw) > tolerance;

				float rateDeg = MathX.Max(0f, config.GetValue(independentRateDeg));
				float partnerFraction = MathX.Clamp(config.GetValue(independentPartnerFraction), 0f, 1f);
				float leftDeltaDeg = AngleBetween(leftRaw, _leftDir) * (180f / MathF.PI);
				float rightDeltaDeg = AngleBetween(rightRaw, _rightDir) * (180f / MathF.PI);

				leftIndependentDev = leftDeviant && leftDeltaDeg > rateDeg && rightDeltaDeg < rateDeg * partnerFraction;
				rightIndependentDev = rightDeviant && rightDeltaDeg > rateDeg && leftDeltaDeg < rateDeg * partnerFraction;

				if (leftIndependentDev || rightIndependentDev)
					_divergentFrames++;
				else
					_divergentFrames = 0;
			}
			else
			{
				leftIndependentDev = false;
				rightIndependentDev = false;
				_divergentFrames = 0;
			}

			// The eye barely moves inside the socket; an origin jump of several
			// centimeters in one frame is a misread, not a real move. The first
			// tracked frame seeds the baseline, since there is nothing to
			// compare against yet. Tracked eyes get the raw normalized direction
			// with no smoothing; untracked eyes hold their last accepted value.
			float originJitter = MathX.Max(0f, config.GetValue(originJitterThreshold)) * 0.001f;

			bool leftDirActive = leftTracked || bothVisibleDir;
			bool rightDirActive = rightTracked || bothVisibleDir;

			if (leftDirActive)
			{
				float3 leftOrigin = ToFloat3(gazeData.leftEye.origin);
				// Only a finite origin may seed the jitter baseline; a bad
				// frame before any baseline exists is skipped entirely.
				if (!IsFinite(leftOrigin))
				{
					leftOrigin = _leftOrigin;
					if (_leftOriginInit)
						_lastLeftOrigin = leftOrigin;
				}
				else if (!_leftOriginInit)
				{
					_leftOriginInit = true;
					_lastLeftOrigin = leftOrigin;
				}
				else if ((leftOrigin - _lastLeftOrigin).Magnitude > originJitter)
				{
					leftOrigin = _lastLeftOrigin;
				}
				if (_leftOriginInit)
					_lastLeftOrigin = leftOrigin;

				_leftDir = NormalizeSafe(leftRaw, _leftDir);
				_leftOrigin = leftOrigin;
			}

			if (rightDirActive)
			{
				float3 rightOrigin = ToFloat3(gazeData.rightEye.origin);
				if (!IsFinite(rightOrigin))
				{
					rightOrigin = _rightOrigin;
					if (_rightOriginInit)
						_lastRightOrigin = rightOrigin;
				}
				else if (!_rightOriginInit)
				{
					_rightOriginInit = true;
					_lastRightOrigin = rightOrigin;
				}
				else if ((rightOrigin - _lastRightOrigin).Magnitude > originJitter)
				{
					rightOrigin = _lastRightOrigin;
				}
				if (_rightOriginInit)
					_lastRightOrigin = rightOrigin;

				_rightDir = NormalizeSafe(rightRaw, _rightDir);
				_rightOrigin = rightOrigin;
			}

			// If exactly one eye has usable tracking, the other copies its
			// direction, origin, openness and shapes so a dropped eye never
			// drifts, vibrates or closes on its own. Each eye keeps its own raw
			// pupil reading. A closed eye keeps its own closure instead of being
			// overwritten with the good eye's open data. If both eyes drop, each
			// holds its last direction.
			bool leftMirror = leftTracked != rightTracked && rightTracked && !leftClosed;
			bool rightMirror = leftTracked != rightTracked && leftTracked && !rightClosed;

			float3 leftOutDir = leftMirror ? _rightDir : _leftDir;
			float3 rightOutDir = rightMirror ? _leftDir : _rightDir;
			float3 leftOutOrigin = leftMirror ? _rightOrigin : _leftOrigin;
			float3 rightOutOrigin = rightMirror ? _leftOrigin : _rightOrigin;
			float leftOutPupil = leftPupil;
			float rightOutPupil = rightPupil;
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
			bool leftEffective = (leftStatus || leftMirror || bothVisibleDir) && !calibrating;
			bool rightEffective = (rightStatus || rightMirror || bothVisibleDir) && !calibrating;

			ComputeShapes(MathX.Clamp01(_leftOpen), ref _leftShapeBaseline, deltaTime, leftEyeOpen, closedThreshold, out float leftWiden, out float leftSqueeze);
			ComputeShapes(MathX.Clamp01(_rightOpen), ref _rightShapeBaseline, deltaTime, rightEyeOpen, closedThreshold, out float rightWiden, out float rightSqueeze);

			// A closed eyelid (Invalid eye status) emits no shapes; calibration
			// holds the lids closed and emits none either.
			if (leftClosed || calibrating)
			{
				leftWiden = 0f;
				leftSqueeze = 0f;
			}
			if (rightClosed || calibrating)
			{
				rightWiden = 0f;
				rightSqueeze = 0f;
			}

			// A mirrored untracked eye has no usable baseline of its own, so it
			// takes the good eye's shapes instead of computing its own against a
			// frozen divergent baseline.
			if (leftMirror)
			{
				leftWiden = rightWiden;
				leftSqueeze = rightSqueeze;
			}
			if (rightMirror)
			{
				rightWiden = leftWiden;
				rightSqueeze = leftSqueeze;
			}

			if (_divergentFrames >= MathX.Max(1, config.GetValue(divergenceFrames)))
			{
				// Mirror the independently moving deviant eye explicitly. The
				// mirrored eye takes the steady partner's current-frame direction,
				// origin, openness and shapes (its own raw pupil), so there is no
				// frame of lag and the pair reads as converged instead of crossing.
				if (leftIndependentDev)
				{
					leftOutDir = _rightDir;
					leftOutOrigin = _rightOrigin;
					// A closed left eye (Invalid status) keeps its own closure and
					// zero shapes instead of inheriting the open partner's lid
					// state through the mirror.
					if (!leftClosed)
					{
						leftOutOpen = _rightOpen;
						leftWiden = rightWiden;
						leftSqueeze = rightSqueeze;
					}
					else
					{
						leftOutOpen = _leftOpen;
						leftWiden = 0f;
						leftSqueeze = 0f;
					}
				}
				else if (rightIndependentDev)
				{
					rightOutDir = _leftDir;
					rightOutOrigin = _leftOrigin;
					if (!rightClosed)
					{
						rightOutOpen = _leftOpen;
						rightWiden = leftWiden;
						rightSqueeze = leftSqueeze;
					}
					else
					{
						rightOutOpen = _rightOpen;
						rightWiden = 0f;
						rightSqueeze = 0f;
					}
				}
				else
				{
					// Fallback: counter fired while neither flag is set (config
					// change mid-stream); keep the farther-from-combined selection.
					float3 combinedRaw = NormalizeSafe(ToFloat3(gazeData.gaze.forward), _combinedDir);
					if (AngleBetween(leftRaw, combinedRaw) >= AngleBetween(rightRaw, combinedRaw))
					{
						leftOutDir = _rightDir;
						leftOutOrigin = _rightOrigin;
						if (!leftClosed)
						{
							leftOutOpen = _rightOpen;
							leftWiden = rightWiden;
							leftSqueeze = rightSqueeze;
						}
						else
						{
							leftOutOpen = _leftOpen;
							leftWiden = 0f;
							leftSqueeze = 0f;
						}
					}
					else
					{
						rightOutDir = _leftDir;
						rightOutOrigin = _leftOrigin;
						if (!rightClosed)
						{
							rightOutOpen = _leftOpen;
							rightWiden = leftWiden;
							rightSqueeze = leftSqueeze;
						}
						else
						{
							rightOutOpen = _rightOpen;
							rightWiden = 0f;
							rightSqueeze = 0f;
						}
					}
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
				float3 combinedRawOrigin = ToFloat3(gazeData.gaze.origin);
				if (IsFinite(combinedRawOrigin))
					_combinedOrigin = combinedRawOrigin;
			}

			_outCombinedDir = _combinedDir;
			_outCombinedOrigin = _combinedOrigin;

			UpdateEye(_combinedDir, _combinedOrigin, combinedStatus, combinedPupil, combinedOpen, combinedWiden, combinedSqueeze, eyes.CombinedEye);

			// Yes, I am aware convergence distance and focus distance are NOT the same thing.
			if (combinedStatus && gazeData.focusDistance > 0.0)
				eyes.ConvergenceDistance = (float)gazeData.focusDistance;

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
		// degenerate or its length is NaN/Infinity, so no input ever produces
		// NaN downstream.
		private static float3 NormalizeSafe(float3 v, float3 fallback)
		{
			float length = v.Magnitude;
			bool finite = length > 1e-6f && !float.IsInfinity(length) && !float.IsNaN(length);
			if (finite)
				return v / length;
			return IsFinite(fallback) ? fallback.Normalized : float3.Forward;
		}

		private static bool IsFinite(float3 v)
		{
			return !float.IsNaN(v.x) && !float.IsInfinity(v.x)
				&& !float.IsNaN(v.y) && !float.IsInfinity(v.y)
				&& !float.IsNaN(v.z) && !float.IsInfinity(v.z);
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