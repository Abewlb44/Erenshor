using System;
using UnityEngine;
using UnityEngine.AI;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private PaladinChargeMotion paladinMarch;

        private static bool TryPaladinMarchLanding(Character caster, Character target, out Vector3 landing)
        {
            var origin = caster.transform.position;
            var delta = Vector3.ProjectOnPlane(target.transform.position - origin, Vector3.up);
            landing = origin;
            if (delta.magnitude <= 2.4f) return true;
            var desired = target.transform.position - delta.normalized * 2f;
            if (!caster.GetComponent<CharacterController>()
                || !NavMesh.SamplePosition(origin, out var from, 1.1f, NavMesh.AllAreas)
                || !NavMesh.SamplePosition(desired, out var to, 1f, NavMesh.AllAreas)
                || NavMesh.Raycast(from.position, to.position, out _, NavMesh.AllAreas)) return false;
            landing = to.position + Vector3.up * (origin.y - from.position.y);
            return true;
        }

        private void BeginPaladinMarch(Character caster, Character target, Action<Vector3, Vector3> strike)
        {
            if (!TryPaladinMarchLanding(caster, target, out var landing)) return;
            var origin = caster.transform.position;
            var aim = target.transform.position;
            if ((landing - origin).sqrMagnitude < .04f)
            {
                strike(origin, aim);
                return;
            }
            paladinMarch = caster.gameObject.AddComponent<PaladinChargeMotion>();
            paladinMarch.Begin(caster, target, landing, arrived =>
            {
                paladinMarch = null;
                if (arrived && caster && target) strike(origin, aim);
            });
        }
    }

    internal sealed class PaladinChargeMotion : MonoBehaviour
    {
        private Character caster, target;
        private CharacterController controller;
        private Animator animator;
        private Vector3 origin, landing, previous;
        private float time, duration;
        private int activeScene, targetScene;
        private Action<bool> finished;
#if PALADIN_FIXTURE
        internal static string LastAttempt;
        private void Describe(string result) => LastAttempt = $"{result}; t {time:0.00}/{duration:0.00} moved {(previous - origin).magnitude:0.00} remaining {(previous - landing).magnitude:0.00}";
#endif

        internal void Begin(Character owner, Character enemy, Vector3 destination, Action<bool> complete)
        {
            caster = owner;
            target = enemy;
            controller = caster.GetComponent<CharacterController>();
            animator = caster.GetMyAnim();
            previous = origin = caster.transform.position;
            landing = destination;
            activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
            targetScene = target.gameObject.scene.handle;
            duration = Mathf.Clamp(Vector3.Distance(origin, landing) / 22f, .22f, .55f);
            finished = complete;
            var facing = Vector3.ProjectOnPlane(landing - origin, Vector3.up);
            if (facing.sqrMagnitude > .01f) caster.transform.rotation = Quaternion.LookRotation(facing);
            KeystoneVisuals.PaladinMarchWind(caster, duration + .12f);
        }

        private void LateUpdate()
        {
            if (!caster || !caster.Alive || !target || !target.Alive || !controller || !controller.enabled
                || caster.MyStats.Stunned || GameData.Zoning || UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle != activeScene
                || target.gameObject.scene.handle != targetScene
                || (caster.transform.position - previous).sqrMagnitude > .64f)
            {
#if PALADIN_FIXTURE
                Describe($"invalid actor {(!caster || !caster.Alive)} target {(!target || !target.Alive)} controller {(!controller || !controller.enabled)} zone {GameData.Zoning} stunned {caster?.MyStats.Stunned} drift {(caster.transform.position - previous).magnitude:0.0}");
#endif
                End(false);
                return;
            }
            if (animator) animator.SetBool("Running", true);
            time += Time.deltaTime;
            var next = Vector3.Lerp(origin, landing, time / duration);
            var travel = next - caster.transform.position;
            var collisions = controller.Move(travel);
            previous = caster.transform.position;
            if ((collisions & CollisionFlags.Sides) != 0
                && Vector3.ProjectOnPlane(next - previous, Vector3.up).sqrMagnitude > .08f)
            {
#if PALADIN_FIXTURE
                Describe($"side collision {collisions}");
#endif
                End(false);
                return;
            }
            if (time >= duration)
            {
#if PALADIN_FIXTURE
                Describe("completed");
#endif
                End(Vector3.ProjectOnPlane(landing - previous, Vector3.up).sqrMagnitude <= .25f);
            }
        }

        private void End(bool arrived)
        {
            var complete = finished;
            finished = null;
            if (animator) animator.SetBool("Running", false);
            Destroy(this);
            complete?.Invoke(arrived);
        }
    }
}
