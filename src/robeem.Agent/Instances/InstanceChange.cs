namespace robeem.Agent.Instances;

/// <summary>Whether <see cref="InstanceInstaller.AddOrReplace"/> made a new instance or replaced the configuration of one.</summary>
public enum InstanceChange
{
    Added,
    Replaced,
}
