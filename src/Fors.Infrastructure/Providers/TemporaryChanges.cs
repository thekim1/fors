using System.Text.Json.Nodes;

namespace Fors.Infrastructure.Providers;

/// <summary>
/// Changes inside a request that last only while it is written for one provider: disposing puts back what the client sent, since the next
/// target of the alias may need it. A copy to change instead would take a large prompt out of its pooled buffer.
/// </summary>
internal sealed class TemporaryChanges : IDisposable
{
    private readonly Stack<Action> _undo = new();

    public void Set(JsonObject owner, string name, JsonNode? value)
    {
        var present = owner.TryGetPropertyValue(name, out var old);
        owner[name] = value;
        _undo.Push(() =>
        {
            if (present)
            {
                owner[name] = old;
            }
            else
            {
                owner.Remove(name);
            }
        });
    }

    public void Set(JsonArray owner, int index, JsonNode? value)
    {
        var old = owner[index];
        owner[index] = value;
        _undo.Push(() => owner[index] = old);
    }

    public void Remove(JsonObject owner, string name)
    {
        if (owner.TryGetPropertyValue(name, out var old))
        {
            owner.Remove(name);
            _undo.Push(() => owner[name] = old);
        }
    }

    public void Dispose()
    {
        while (_undo.TryPop(out var undo))
        {
            undo();
        }
    }
}
