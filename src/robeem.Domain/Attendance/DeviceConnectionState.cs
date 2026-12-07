namespace robeem.DataModel
{
    /// <summary>
    /// Whether an agent could reach a device the last time it tried. Stored as its name.
    /// </summary>
    public enum DeviceConnectionState
    {
        /// <summary>No agent has reported on the device yet.</summary>
        Unknown,

        Connected,

        Unreachable,
    }
}
