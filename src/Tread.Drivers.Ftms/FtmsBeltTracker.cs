namespace Tread.Drivers.Ftms;

/// <summary>
/// Works out what the belt is doing. FTMS has no belt state of its own: it comes from the machine's status events
/// and training status when it sends them, and from the speed otherwise. Machines get these wrong (the Urevo E3S
/// says "idle" while running), so a moving belt always wins.
/// </summary>
internal sealed class FtmsBeltTracker
{
    private FtmsMachineEvent lastEvent = FtmsMachineEvent.Other;
    private byte? training;
    private bool sessionSeen;
    private bool startPending;
    private double previousSpeed;

    public void OnMachineEvent(FtmsMachineEvent machineEvent)
    {
        if (machineEvent is FtmsMachineEvent.Other or FtmsMachineEvent.ControlLost) return;
        lastEvent = machineEvent == FtmsMachineEvent.Reset ? FtmsMachineEvent.Stopped : machineEvent;
        startPending = machineEvent == FtmsMachineEvent.Started;
    }

    public void OnTrainingStatus(byte status) => training = status;

    public BeltState Next(double speedKmh)
    {
        BeltState state;
        if (speedKmh > 0)
        {
            // Still slowing after a stop or pause; a belt that speeds up again was restarted on the machine itself.
            if (lastEvent is FtmsMachineEvent.Stopped or FtmsMachineEvent.Paused && speedKmh <= previousSpeed)
            {
                state = BeltState.Stopping;
            }
            else
            {
                lastEvent = FtmsMachineEvent.Other;
                state = BeltState.Running;
            }
            sessionSeen = true;
            startPending = false;
        }
        else if (lastEvent == FtmsMachineEvent.Stopped || training == FtmsMachine.TrainingPostWorkout)
        {
            state = BeltState.Idle;
            sessionSeen = false;
        }
        else if (lastEvent == FtmsMachineEvent.Paused) state = BeltState.Paused;
        else if (startPending || training == FtmsMachine.TrainingPreWorkout) state = BeltState.Starting;
        else state = sessionSeen ? BeltState.Paused : BeltState.Idle;

        previousSpeed = speedKmh;
        return state;
    }
}
