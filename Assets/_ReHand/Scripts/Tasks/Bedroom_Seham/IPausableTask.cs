namespace ReHand.Tasks.Bedroom
{
    /// <summary>
    /// A task that can wait between attempts (e.g. while Noor asks "try again?").
    /// While paused the patient cannot grab the task objects; the attempt is not started yet.
    /// </summary>
    public interface IPausableTask
    {
        bool Paused { get; }
        void SetPaused(bool paused);
    }
}
