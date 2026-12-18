using System.Linq;
using ChiefComplaint.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

namespace ChiefComplaint.Tests
{
    /// <summary>
    /// The stored Accreditation data: the rules asset holds the decided table, and the MainBoard scene uses it
    /// (GameManager) with shift-only escalation (PatientDeckManager). Scene values are read through SerializedObject so
    /// no lazy getter writes into a scene the user may have open.
    /// </summary>
    [TestFixture]
    [Category("Data")]
    [Category("Accreditation")]
    public class AccreditationDataTests
    {
        private const string RulesPath = "Assets/Data/Accreditation/AccreditationRules.asset";
        private const string ScenePath = "Assets/Scenes/MainBoard.unity";

        private static AccreditationRulesSO LoadRules()
        {
            var rules = AssetDatabase.LoadAssetAtPath<AccreditationRulesSO>(RulesPath);
            Assert.IsNotNull(rules, $"Missing {RulesPath}.");
            return rules;
        }

        // number, title, minRep, maxCodeBlue, minUpgraded, minCures, maxDeaths
        [TestCase(1, "Initial Review", 8, 1, 2, 3, 1)]
        [TestCase(2, "Clinical Audit", 10, 1, 4, 2, 1)]
        [TestCase(3, "Safety Review", 8, 2, 5, 2, 1)]
        [TestCase(4, "Full Accreditation", 6, 4, 6, 2, 2)]
        public void RulesAsset_InspectionMatchesTheDecidedTable(int number, string title, int minRep, int maxCodeBlue, int minUpgraded, int minCures, int maxDeaths)
        {
            InspectionCriteria c = LoadRules().CriteriaFor(number);
            Assert.IsNotNull(c, $"Inspection {number} is missing.");
            Assert.AreEqual(title, c.title, $"Inspection {number}: title.");
            Assert.AreEqual(minRep, c.minReputation, $"{title}: Reputation at least.");
            Assert.AreEqual(maxCodeBlue, c.maxCodeBlue, $"{title}: Code Blue at most.");
            Assert.AreEqual(minUpgraded, c.minUpgradedCards, $"{title}: Tier 2+ cards at least.");
            Assert.AreEqual(minCures, c.minCuresSinceLast, $"{title}: cures since last at least.");
            Assert.AreEqual(maxDeaths, c.maxDeathsSinceLast, $"{title}: deaths since last at most.");
        }

        [Test]
        public void RulesAsset_FourInspectionsEveryFiveShifts_EndingAtShiftTwenty()
        {
            AccreditationRulesSO rules = LoadRules();
            Assert.AreEqual(5, rules.inspectionEveryNShifts);
            Assert.AreEqual(4, rules.InspectionCount);
            Assert.AreEqual(20, rules.FinalShift);
        }

        /// <summary>Runs <paramref name="check"/> on the MainBoard scene, opening it additively when it isn't loaded.</summary>
        private static void WithScene(System.Action<Scene> check)
        {
            Scene scene = SceneManager.GetSceneByPath(ScenePath);
            bool openedHere = !scene.isLoaded;
            if (openedHere) scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
            try
            {
                check(scene);
            }
            finally
            {
                if (openedHere) EditorSceneManager.CloseScene(scene, true);
            }
        }

        private static T SceneComponent<T>(Scene scene) where T : UnityEngine.Component
        {
            T component = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<T>(true)).FirstOrDefault();
            Assert.IsNotNull(component, $"No {typeof(T).Name} in {ScenePath}.");
            return component;
        }

        [Test]
        public void Scene_GameManager_UsesTheRulesAsset_AndShiftsToWinTwenty()
        {
            AccreditationRulesSO asset = LoadRules();
            WithScene(scene =>
            {
                var so = new SerializedObject(SceneComponent<GameManager>(scene));
                SerializedProperty rulesProp = so.FindProperty("accreditationRules");
                Assert.IsNotNull(rulesProp, "GameManager has no serialised accreditationRules field.");
                Assert.AreSame(asset, rulesProp.objectReferenceValue, $"The scene's GameManager should use {RulesPath}.");
                Assert.AreEqual(20, so.FindProperty("shiftsToWin").intValue, "shiftsToWin is kept at 20 to match the final inspection.");
            });
        }

        [Test]
        public void Scene_PatientDeckManager_EscalatesByShiftOnly_AtFiveAndFifteen()
        {
            WithScene(scene =>
            {
                var so = new SerializedObject(SceneComponent<PatientDeckManager>(scene));
                Assert.AreEqual(0, so.FindProperty("ambulanceCureThreshold").intValue, "Ambulances: cure threshold 0 (by shift only).");
                Assert.AreEqual(0, so.FindProperty("traumaFlightCureThreshold").intValue, "Trauma Flights: cure threshold 0 (by shift only).");
                Assert.AreEqual(5, so.FindProperty("ambulanceShiftThreshold").intValue, "Ambulances arrive from shift 5.");
                Assert.AreEqual(15, so.FindProperty("traumaFlightShiftThreshold").intValue, "Trauma Flights arrive from shift 15.");
            });
        }
    }
}
