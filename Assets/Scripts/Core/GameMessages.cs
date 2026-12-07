using System;
using System.Collections.Generic;
using UnityEngine;

namespace RoadSafety.Core
{
    /// <summary>
    /// Small message bus between the world and the HUD, so world scripts never touch the UI:
    /// <code>
    ///     GameMessages.Say(Lines.LightTurnsRed);     // the avatar says it (bubble + voice)
    ///     GameMessages.PlaySfx(myClip);              // short sound effect (respects the SFX setting)
    /// </code>
    /// Texts are Modern Standard Arabic, in logical order (the HUD shapes them with ArabicText).
    /// The lines of <see cref="Lines"/> also have a recorded voice (Resources/Audio/VO), because
    /// 5-year-olds can't read yet.
    /// </summary>
    public static class GameMessages
    {
        /// <summary>Raised when the avatar must say something.</summary>
        public static event Action<string> Said;

        /// <summary>Raised when lines must be read aloud only (menus, end screen), one after the other.</summary>
        public static event Action<string[]> Spoken;

        /// <summary>Reads these Arabic lines aloud with the child voice, without a bubble (US 5.1).</summary>
        public static void Speak(params string[] arabicLines)
        {
            if (arabicLines != null && arabicLines.Length > 0)
                Spoken?.Invoke(arabicLines);
        }

        /// <summary>Raised when a sound effect must be played by the HUD.</summary>
        public static event Action<AudioClip> SfxRequested;

        /// <summary>Who says the current line: null = the friend in the car, else a person in the street.</summary>
        public static Transform Speaker { get; private set; }
        /// <summary>Until when the bubble stays on <see cref="Speaker"/>.</summary>
        public static float SpeakerUntil { get; private set; }

        /// <summary>The friend in the car says it (bubble + voice + gesture).</summary>
        public static void Say(string arabicText)
        {
            if (string.IsNullOrEmpty(arabicText)) return;
            Speaker = null;
            Said?.Invoke(arabicText);
        }

        /// <summary>A person of the street says it (the pedestrian's own "thank you"): the bubble points at them, the friend stays quiet.</summary>
        public static void SayFrom(Transform who, string arabicText)
        {
            if (string.IsNullOrEmpty(arabicText)) return;
            if (who == null) { Say(arabicText); return; }
            Speaker = who;
            SpeakerUntil = Time.time + 3.5f;
            Said?.Invoke(arabicText);
        }

        public static void PlaySfx(AudioClip clip)
        {
            if (clip != null)
                SfxRequested?.Invoke(clip);
        }

        // "Enter Play Mode" without domain reload keeps static events alive between two Play
        // sessions: clear them so old listeners from the previous session are not called.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Said = null;
            Spoken = null;
            Speaker = null;
            SfxRequested = null;
        }
    }

    /// <summary>Arabic texts used by the rules, in one place so they stay consistent.</summary>
    public static class Lines
    {
        public const string SeatbeltFirst = "ضع حزام الأمان\nقبل أن تنطلق!";
        public const string SeatbeltDone = "أحسنت! حزام الأمان يحميك";
        public const string Collision = "انتبه، انظر\nقبل أن تتقدّم!";
        public const string LightTurnsRed = "الضوء أحمر،\nتوقّف قبل الخط!";
        public const string LightGreenGo = "الضوء أخضر،\nيمكنك الانطلاق!";
        public const string RanRedLight = "توقّف! لا نمرّ\nعندما يكون الضوء أحمر";
        public const string WellDoneRedLight = "أحسنت! انتظرت\nالضوء الأخضر";
        public const string PedestrianWaiting = "طفل يريد أن يعبر،\nتوقّف ليمرّ";
        public const string PedestrianViolation = "قف! اترك المشاة\nيعبرون أوّلًا";
        public const string PedestrianThanks = "شكرًا! أنت سائق لطيف";
        public const string KidsPlaying = "انتبه! أطفال يلعبون،\nخفّف السرعة";
        public const string SlowedDown = "أحسنت! خفّفت السرعة\nفي الوقت المناسب";
        public const string BallTooFast = "انتبه للكرة!";
        public const string Finish = "وصلت بالسلامة!";
        public const string WrongLane = "انتبه! سيّارة أمامك";
        public const string TryAgain = "لا بأس! لنحاول مرة أخرى";
        public const string HitPedestrian = "انتبه! كدت تصدم شخصًا";
        // warnings before each danger, so the child knows what is coming
        public const string WarnOldMan = "انتبه! جدّ يريد أن يعبر الطريق،\nهو يمشي ببطء، انتظره";
        public const string WarnPhone = "انتبه! هذا الشخص ينظر إلى هاتفه\nولا يرى السيّارات";
        public const string WarnChild = "انتبه! طفل صغير قرب الطريق،\nخفّف السرعة";
        public const string WarnLight = "انتبه! إشارة مرور أمامك،\nراقب لونها";
        public const string WarnCrosswalk = "انتبه! ممرّ للمشاة أمامك،\nقد يعبر أحد";
        public const string WarnCurve = "انتبه! منعطف أمامك،\nخفّف السرعة";
        public const string WarnFinish = "اقتربنا من النهاية،\nواصل بحذر";
        public const string WarnCarAhead = "انتبه! سيّارة قادمة،\nابقَ في طريقك";
        public const string WarnBus = "انتبه! حافلة متوقّفة،\nقد يخرج طفل من ورائها";

        private static readonly Dictionary<string, string> Voices = new Dictionary<string, string>
        {
            { SeatbeltFirst, "VO_Seatbelt_ar" },
            { SeatbeltDone, "vo_belt_done" },
            { Collision, "vo_collision" },
            { LightTurnsRed, "vo_light_red" },
            { LightGreenGo, "vo_light_green" },
            { RanRedLight, "vo_ran_red" },
            { WellDoneRedLight, "vo_well_done_red" },
            { PedestrianWaiting, "vo_ped_waiting" },
            { PedestrianViolation, "vo_ped_violation" },
            { PedestrianThanks, "vo_thanks" },
            { KidsPlaying, "vo_kids" },
            { SlowedDown, "vo_slowed" },
            { BallTooFast, "vo_ball" },
            { Finish, "vo_finish" },
            { WrongLane, "vo_wrong_lane" },
            { TryAgain, "vo_try_again" },
            { HitPedestrian, "vo_hit_pedestrian" },
            { WarnOldMan, "vo_warn_oldman" },
            { WarnPhone, "vo_warn_phone" },
            { WarnChild, "vo_warn_child" },
            { WarnBus, "vo_warn_bus" },
            { WarnLight, "vo_warn_light" },
            { WarnCrosswalk, "vo_warn_crosswalk" },
            { WarnCurve, "vo_warn_curve" },
            { WarnFinish, "vo_warn_finish" },
            { WarnCarAhead, "vo_warn_car" },
        };

        private static readonly Dictionary<string, AudioClip> Cache = new Dictionary<string, AudioClip>();

        /// <summary>
        /// The voice clip for this line, or null if it has none. Named lines use Resources/Audio/VO/&lt;name&gt;;
        /// every other Arabic text of the game (menus, badges, end screen) has its clip in
        /// Resources/Audio/VO/Auto/vo_&lt;hash&gt; (RoadSafety > Audio, see README), so every instruction is spoken.
        /// </summary>
        public static AudioClip VoiceFor(string line)
        {
            if (string.IsNullOrEmpty(line))
                return null;
            if (!Voices.TryGetValue(line, out string file))
                file = "Auto/vo_" + Hash(System.Text.RegularExpressions.Regex.Replace(line, @" \(\d+\)$", "")); // "... (2)" on the end screen
            if (!Cache.TryGetValue(file, out AudioClip clip) || clip == null)
            {
                clip = Resources.Load<AudioClip>("Audio/VO/" + file);
                if (clip == null && !file.StartsWith("Auto/")) // not recorded yet: the generated voice, if any
                    clip = Resources.Load<AudioClip>("Audio/VO/Auto/vo_" + Hash(line));
                Cache[file] = clip;
            }
            return clip;
        }

        /// <summary>FNV-1a 32-bit hash of the UTF-8 text (same as Tools/make_voices.py), as 8 hex digits.</summary>
        public static string Hash(string text)
        {
            uint h = 2166136261;
            foreach (byte b in System.Text.Encoding.UTF8.GetBytes(text.Replace("\r", "")))
            {
                h ^= b;
                h *= 16777619;
            }
            return h.ToString("x8");
        }
    }
}
