using Borough.Core.Movement;

namespace Borough.Core.Entities;

public sealed partial class World
{
    private Router? _router;

    /// <summary>The one routing seam every engine asks its journey questions through.</summary>
    /// <remarks>
    /// Host state, never saved or hashed. A reloaded World starts with an empty cache and one worker,
    /// and answers the same questions with the same bits.
    /// </remarks>
    public Router Router => _router ??= new Router(Roads);
}
