using UnityEngine;

namespace ProceduralWorld.Life
{
    // A deterministic, self-steering rigid-body EBT swimmer behind the IAvatar seam (STEP 2a: yaw-only,
    // horizontal plane). NO GameObject / PhysX -- it wraps a SwimEval.Sim live body advanced on the colony's
    // fixed step (ColonyAvatars.FixedTick). Turning EMERGES from the asymmetric-gait force law; the P-controller
    // (LatchTurnCmd, steering on the COM travel direction) only biases the gait. Spec §7 (wrapper), §6.1/§6.3.
    internal sealed class SteerableEbtBody : IAvatar
    {
        readonly SwimEval.Sim _sim;
        Vector3 _waterVel;
        bool _alive = true;

        // Fixed-Dt ACCUMULATOR (spec §6.1, adapted to this project's clock): the eval Dt = 1/120 s does NOT
        // divide the project's fixedDeltaTime (0.02 s) into a whole N, so a fixed N would run the near body off
        // world time. Instead carry the sub-Dt remainder and run floor(accum / Dt) substeps per Tick -- a
        // DETERMINISTIC 2,2,3,... pattern (averaging 2.4) for the constant fixedDeltaTime, so the body advances
        // real time exactly while every substep is the eval-identical Dt. Per-body state; constant fixedDt =>
        // bit-reproducible substep sequence.
        float _accum;

        internal SteerableEbtBody(SwimEval.Sim sim) { _sim = sim; }

        internal SwimEval.Sim Sim => _sim;

        // Mechanical work the body has done on the fluid so far (shed-wake KE + axial-drag dissipation),
        // accumulated by StepLive. SP2 debits energy from this; here it is exposed but consumed by nothing.
        internal float WorkDone => _sim.LiveWork;
        internal float YawRate => _sim.OmegaNow();                                  // rad/s (yaw)
        internal float Speed => _sim.Velocity.magnitude;                            // m/s (COM)
        internal float OmegaRatio => Mathf.Abs(_sim.OmegaNow()) / SwimEval.Sim.MaxOmegaBackstop;   // |ω|/MaxOmega -- must stay < 1 (drag-set turns, §11.1)

        public bool IsAlive => _alive;
        internal void Kill() => _alive = false;

        // COM-direct (spec §11.3): the live Sim tracks the COM in _xCom, so this is the body's world position.
        public Vector3 Center => _sim.ComNow();

        public Vector3 DesiredHeading { set => _sim.SetDesiredHeading(value); }
        public Vector3 WaterVel { set { _waterVel = value; _sim.SetWaterVel(value); } }

        // Deterministic fixed-step advance (spec §6.3, 2a horizontal subset). Latch the P-controller ONCE per
        // Tick (re-deriving per substep would make the policy input non-constant as the body rotates), then run
        // the accumulated whole-Dt substeps, carrying the passive water transport into the COM each substep
        // (drift is transport into _xCom, NOT a _vCom impulse the drag would fight -- spec §6.3).
        public void Tick(float fixedDt)
        {
            _sim.LatchTurnCmd();
            _accum += fixedDt;
            int steps = (int)(_accum / SwimEval.Dt);
            _accum -= steps * SwimEval.Dt;
            for (int k = 0; k < steps; k++)
            {
                _sim.StepLive();
                _sim.AddWorldDrift(_waterVel * SwimEval.Dt);
            }
        }

        // Depth safety clamp (matches SwimmerAvatar / Move): keep the COM below the surface. In 2a there is no
        // vertical DOF (_vCom.y == 0), so the COM holds its spawn depth -- this only bites if spawned too shallow.
        public void ClampBelowSurface(float seaY) => _sim.ClampColumn(seaY - 320f, seaY - 1.5f);
    }

    // Builds SteerableEbtBody instances from an Ent's genome -- PURE / deterministic, NO GameObjects/PhysX and
    // NO navigation draw. FoodHeading draws navRng and MUST stay on the fixed step (spec §6.5, the core coupling
    // bug), so the initial facing is a fixed default (+Z); the P-controller aims the body at food on the first
    // FixedTick. Spec §7.
    internal sealed class EbtAvatarFactory : IAvatarFactory
    {
        public IAvatar Make(Ent e)
        {
            var segs = SwimEval.Reconstruct(e.genome, out int tail);
            SwimEval.CenterOfMass(segs, out float mBody);
            var sim = SwimEval.Sim.CreateLive(segs, tail, mBody, e.genome.swimFreq, Vector3.forward, e.pos);
            return new SteerableEbtBody(sim);
        }

        public void Destroy(IAvatar a) { if (a is SteerableEbtBody b) b.Kill(); }
    }
}
