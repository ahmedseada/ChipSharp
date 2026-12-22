namespace ChipSharp.Simulators.Renode.Migrant;

/// <summary>
/// ChipSharp's own stand-in (not a port) for Antmicro.Migrant's Transient attribute, which marks what Renode's save
/// states leave out (an event's subscribers, as STM32_UART's CharReceived): chipsim has no save states, so it marks only,
/// and a ported model keeps its <c>[field: Transient]</c> with its using changed to this namespace.
/// </summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property | AttributeTargets.Event | AttributeTargets.Class)]
public sealed class TransientAttribute : Attribute
{
}
