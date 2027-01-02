using System.Text.Json;
using Relatude.DB.NodeServer.Operations;

namespace Relatude.DB.Agents;

/// <summary>
/// The agents' view of one domain of the server's <see cref="OperationRegistry"/>: which of its operations a caller is
/// given as tools, by what names, and how their arguments and answers are held in check. Thread-safe.
/// </summary>
public abstract class ToolSet(OperationRegistry operations, string domain) {
    static readonly string[] toolCallers = [OperationCallers.Agent, OperationCallers.Conversation, OperationCallers.Script];
    static readonly JsonElement none = ToolJson.Schema("{}");

    protected OperationRegistry Operations { get; } = operations;

    /// <summary>
    /// The most a tool may answer, in characters of JSON: an answer over it is refused, telling the agent to ask for
    /// less, as a model reads every character it is sent.
    /// </summary>
    public int MaxResultChars { get; set; } = 80_000;

    /// <summary>What a model calls a tool: its name with an underscore for each dot, as model APIs take no dots ("web.fetch" is web_fetch).</summary>
    public static string NameOf(Operation tool) => tool.Name.Replace('.', '_');

    /// <summary>The tools the caller may call, in the order they were added: the same list every time, so a client can cache it.</summary>
    public IReadOnlyList<Operation> List(ToolCaller caller) =>
        [.. Operations.All.Where(o => IsTool(o) && o.AllowsAny(caller.Callers) && allows(caller, o) && IsActive(o.Module))];

    /// <summary>The tools listed to the caller as tools of their own (<see cref="Operation.Core"/>): what a model is given.</summary>
    public virtual IReadOnlyList<Operation> Listed(ToolCaller caller) => [.. List(caller).Where(o => o.Core)];

    protected bool IsTool(Operation o) => o.Domain == domain && o.AllowsAny(toolCallers);

    /// <summary>Whether a module's tools are there now.</summary>
    protected virtual bool IsActive(string? module) => true;

    /// <summary>A refusal the agent is told.</summary>
    protected virtual OperationRefusedException Refused(int status, string message) => new(status, message);

    // one that names no area is for callers limited to none
    static bool allows(ToolCaller caller, Operation o) => o.Area == null ? caller.Areas == null : caller.Allows(o.Area);

    /// <summary>The tool of a name, its own or the one a model calls it by, and the arguments as an object; refused where the caller may not call it.</summary>
    protected (Operation Tool, JsonElement Arguments) Find(string name, JsonElement? arguments, ToolCaller caller) {
        var tool = Operations.All.FirstOrDefault(o => IsTool(o) && (o.Name == name || NameOf(o) == name) && o.AllowsAny(caller.Callers))
            ?? throw Refused(404, "There is no tool named \"" + name + "\". ");
        if (!IsActive(tool.Module)) throw Refused(403, "The tool " + name + " belongs to the module \"" + tool.Module + "\", which is not active on this site. ");
        if (!allows(caller, tool)) throw Refused(403, "This agent may not use " + name + ": its key does not include \"" + tool.Area + "\". ");
        var args = arguments is { ValueKind: not (JsonValueKind.Undefined or JsonValueKind.Null) } given ? given : none;
        if (args.ValueKind != JsonValueKind.Object) throw Refused(400, "The arguments of " + name + " are an object. ");
        return (tool, args);
    }

    /// <summary>What a tool answered as JSON; refused where it is more than the caller is answered at once.</summary>
    protected JsonElement Answer(string name, object? result, ToolCaller caller) {
        var json = JsonSerializer.SerializeToElement(result, ToolJson.Options);
        var length = json.GetRawText().Length;
        var most = caller.MaxResultChars ?? MaxResultChars;
        if (length > most) throw Refused(413, "The answer of " + name + " is " + length + " characters, more than the " + most + " a tool may answer. Ask for less: fewer items, fewer fields, a narrower question. ");
        return json;
    }
}
