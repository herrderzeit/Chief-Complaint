using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using ChiefComplaint.Cards.Data;
using ChiefComplaint.Cards.Interaction;
using ChiefComplaint.Core;

/// <summary>
/// Restarting after a game over reloads MainBoard, which destroys every scene object. Managers that create
/// themselves at runtime must come back after the reload, not only on the first load of a play session.
/// </summary>
public class SceneReloadPlayModeTests
{
    [UnityTest]
    public IEnumerator StaffSynergyManager_AfterSceneReload_IsRecreatedAndPairsDoctorWithNurse()
    {
        SceneManager.LoadScene("MainBoard");
        yield return null;
        yield return null;
        var first = StaffSynergyManager.Instance;
        Assert.IsNotNull(first, "StaffSynergyManager should exist after the first load.");

        // The Game Over screen's Restart button does exactly this.
        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        yield return null;
        yield return null;

        var second = StaffSynergyManager.Instance;
        Assert.IsNotNull(second, "StaffSynergyManager should be recreated after the scene reloads.");
        Assert.AreNotSame(first, second, "The reloaded scene should have a fresh manager.");

        var doctor = NewStaff("Test Doctor", CardTag.Doctor);
        var nurse = NewStaff("Test Nurse", CardTag.Nurse);
        RaiseCardPlayed(doctor);
        RaiseCardPlayed(nurse);

        Assert.IsTrue(second.TeamReady, "Playing a Doctor and a Nurse after a restart should make the team ready.");
        Assert.AreSame(doctor, second.ReadyDoctor);
        Assert.AreSame(nurse, second.ReadyNurse);

        Object.Destroy(doctor);
        Object.Destroy(nurse);
    }

    private static ActionCardSO NewStaff(string name, CardTag tag)
    {
        var card = ScriptableObject.CreateInstance<ActionCardSO>();
        card.cardName = name;
        card.tags.Add(tag);
        card.powerTier = 1;
        return card;
    }

    // Goes through the real DraggableCard.OnCardPlayed event, so the test fails if the manager isn't subscribed.
    private static void RaiseCardPlayed(ActionCardSO card)
    {
        var field = typeof(DraggableCard).GetField("OnCardPlayed", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.IsNotNull(field, "DraggableCard.OnCardPlayed backing field not found.");
        var handler = field.GetValue(null) as System.Action<ActionCardSO, Vector3>;
        Assert.IsNotNull(handler, "Nothing is listening to DraggableCard.OnCardPlayed.");
        handler(card, Vector3.zero);
    }
}
