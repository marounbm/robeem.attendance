using System.ComponentModel.DataAnnotations;

namespace robeem.Contracts.Attendance.Agent;

public sealed class AgentInput
{
    [Required]
    [StringLength(255)]
    public string Name { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;
}
