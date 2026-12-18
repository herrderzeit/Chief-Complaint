using System.Collections.Generic;
using System.Text;
using ChiefComplaint.Cards.Data;
using Unity.Scripting.LifecycleManagement;

namespace ChiefComplaint.Cards.Views
{
    /// <summary>
    /// Turns a patient's <see cref="PatientTrigger"/> list into short card-face text, so the player can see
    /// why (for example) a Red Tape card has turned up in their hand. Mirrors what
    /// <see cref="PatientCardView"/> does when it executes each trigger.
    /// </summary>
    // Builder is a scratch buffer cleared before every use, so it needs no reset on entering play mode.
    [NoAutoStaticsCleanup]
    public static class PatientTriggerText
    {
        private static readonly StringBuilder Builder = new StringBuilder(128);

        /// <summary>
        /// One line per trigger (e.g. "<b>If lost:</b> -8 Rep"), or an empty string when the patient has none.
        /// Triggers with no condition or no effect are skipped, as they never fire.
        /// </summary>
        public static string Describe(IReadOnlyList<PatientTrigger> triggers)
        {
            if (triggers == null || triggers.Count == 0) return string.Empty;

            Builder.Clear();
            for (int i = 0; i < triggers.Count; i++)
            {
                string line = Describe(triggers[i]);
                if (line.Length == 0) continue;
                if (Builder.Length > 0) Builder.Append('\n');
                Builder.Append(line);
            }
            return Builder.ToString();
        }

        /// <summary>A single trigger as "<b>When:</b> effect", or an empty string if it can never fire.</summary>
        public static string Describe(PatientTrigger trigger)
        {
            string when = ConditionLabel(trigger.condition);
            string what = Effect(trigger);
            if (when == null || what.Length == 0) return string.Empty;
            return $"<b>{when}:</b> {what}";
        }

        private static string ConditionLabel(PatientTriggerCondition condition) => condition switch
        {
            PatientTriggerCondition.OnSpawn     => "On arrival",
            PatientTriggerCondition.OnDeath     => "If lost",
            PatientTriggerCondition.OnDiagnosed => "Each diagnosis",
            PatientTriggerCondition.OnCured     => "On discharge",
            PatientTriggerCondition.OnTurnEnd   => "Each new shift", // fires during the next shift's decay, after AP refills
            _ => null
        };

        /// <summary>
        /// What a trigger does, without its condition (e.g. "-2 AP", "2 Red Tape cards to your hand"), or an empty
        /// string for an effect that does nothing. Also used for the popup when the trigger fires.
        /// </summary>
        public static string Effect(PatientTrigger trigger)
        {
            // Gain/Lose effects never move against their name (a negative value does nothing), as in ExecuteTriggers.
            int amount = trigger.effectValue < 0 ? 0 : trigger.effectValue;
            // Add-card effects add Effect Value copies: a random Red Tape card each when no card is set.
            string card = trigger.cardReference != null ? trigger.cardReference.cardName : "Red Tape card";
            string cards = amount == 1 ? card
                : trigger.cardReference != null ? $"{amount}x {card}" : $"{amount} Red Tape cards";

            return trigger.effect switch
            {
                PatientTriggerEffect.GainAP           => $"+{amount} AP",
                PatientTriggerEffect.LoseAP           => $"-{amount} AP",
                PatientTriggerEffect.GainReputation   => $"+{amount} Rep",
                PatientTriggerEffect.LoseReputation   => $"-{amount} Rep",
                PatientTriggerEffect.DrawCard         => amount == 1 ? "draw 1 card" : $"draw {amount} cards",
                PatientTriggerEffect.DiscardCard      => amount == 1 ? "discard 1 card" : $"discard {amount} cards",
                PatientTriggerEffect.ChangeStability  => trigger.effectValue >= 0
                                                            ? $"+{trigger.effectValue} stability"
                                                            : $"{trigger.effectValue} stability",
                PatientTriggerEffect.AddCardToDiscard => amount == 0 ? string.Empty : $"{cards} to your discard pile",
                PatientTriggerEffect.AddCardToHand    => amount == 0 ? string.Empty : $"{cards} to your hand",
                _ => string.Empty
            };
        }
    }
}
