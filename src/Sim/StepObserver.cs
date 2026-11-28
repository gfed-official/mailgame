namespace PerformativeMail.Sim
{
    /// <summary>
    /// The parts of <see cref="SimWorld.Step"/>, after doc 07 §4's loop, in the order they run (some
    /// come twice: the pumps before the fight, the run's events before the belts).
    /// </summary>
    public enum StepPhase : byte
    {
        /// <summary>The step begins (nothing has run).</summary>
        Start,
        /// <summary>Requests and inputs applied (doc 07 §4 Inputs.Apply).</summary>
        Inputs,
        /// <summary>Carriers moved (Players.Step).</summary>
        Players,
        /// <summary>Bikes, trucks and boats moved (Vehicles.Step).</summary>
        Vehicles,
        /// <summary>NPC drivers and captains, the docks (Agents.Step, the drivers' half).</summary>
        Drivers,
        /// <summary>Pumps, pipes, belts, inserters, sorters (Automation.Step).</summary>
        Automation,
        /// <summary>The raid, raiders, turrets, damage, deaths and drops (Agents.Step's raiders and Combat.Resolve).</summary>
        Combat,
        /// <summary>Spawning, backlog, deadlines and their pay (Mail.Step and Economy.Flush).</summary>
        Mail,
        /// <summary>Run events, carriers away, the phase clocks (Run.Step).</summary>
        Run,
    }

    /// <summary>
    /// Told as each phase of a <see cref="SimWorld.Step"/> ends (tools/Bench's per-system tick cost and
    /// allocations). The Sim reads no clock itself (ADR-0006): whoever watches does, and a world nobody
    /// watches pays a null check a phase.
    /// </summary>
    public interface IStepObserver
    {
        void Phase(StepPhase ended);
    }
}
