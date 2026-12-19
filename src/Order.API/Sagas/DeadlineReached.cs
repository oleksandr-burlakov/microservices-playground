namespace Order.API.Sagas;

/// <summary>
/// Published by <see cref="DeadlineSweeper"/> when a saga's <c>DeadlineAt</c> has passed. Internal to Order.API.
/// The saga acts on it only while <see cref="Token"/> matches its current <c>DeadlineToken</c>.
/// </summary>
public class DeadlineReached
{
    public Guid OrderId { get; set; }
    public Guid Token { get; set; }
}
