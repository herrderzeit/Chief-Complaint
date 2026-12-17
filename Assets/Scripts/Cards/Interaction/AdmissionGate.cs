using System;
using ChiefComplaint.Cards.Views;
using Unity.Scripting.LifecycleManagement;

namespace ChiefComplaint.Cards.Interaction
{
    /// <summary>
    /// Lets another system (the intake check) react when a patient is first moved from Triage into a Ward bed.
    /// The patient is already in the bed when this fires; the listener decides whether they stay.
    /// </summary>
    // Statics are reset by ResetStatics.
    [NoAutoStaticsCleanup]
    public static class AdmissionGate
    {
        /// <summary>Raised after a patient takes their first Ward bed.</summary>
        public static event Action<PatientCardView> OnFirstAdmission;

        /// <summary>Called by <see cref="DraggablePatient"/> once the patient has snapped into their first bed.</summary>
        public static void NotifyFirstAdmission(PatientCardView patient) => OnFirstAdmission?.Invoke(patient);

        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => OnFirstAdmission = null;
    }
}
