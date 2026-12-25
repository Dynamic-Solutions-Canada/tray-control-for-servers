using System.Text.Json.Serialization;
using TrayControlForServers.Services.Config;
using TrayControlForServers.Services.Presentation;

namespace TrayControlForServers.Core.Protocol;

// What the core tells the interface: one JSON object per line, told apart by "type". Everything is ready to show, in the
// interface language, so the interface never has to know a rule. docs/linux.md describes the exchange.

/// <summary>A line to the interface.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(HelloMessage), "hello")]
[JsonDerivedType(typeof(TextsMessage), "texts")]
[JsonDerivedType(typeof(SettingsMessage), "settings")]
[JsonDerivedType(typeof(ListMessage), "list")]
[JsonDerivedType(typeof(ReadingMessage), "reading")]
[JsonDerivedType(typeof(PageMessage), "page")]
[JsonDerivedType(typeof(ReplyMessage), "reply")]
public abstract record Message;

/// <summary>The first line, once. The texts, settings and list follow it by themselves.</summary>
/// <param name="ReplacedSettings">Where an unreadable settings file was kept when defaults took its place, or null. The user must be told.</param>
/// <param name="ConfigPath">The user's SSH config.</param>
public sealed record HelloMessage(bool IsFirstRun, string? ReplacedSettings, string ConfigPath) : Message;

/// <summary>Every text of the interface, sent again when the language changes.</summary>
/// <param name="SingularCounts">The numbers for which the language uses the ".one" form of a text.</param>
/// <param name="Languages">The languages to choose from.</param>
public sealed record TextsMessage(string Locale, IReadOnlyDictionary<string, string> Texts, IReadOnlyList<int> SingularCounts, IReadOnlyList<LanguageItem> Languages) : Message;

/// <param name="Name">What it calls itself.</param>
public sealed record LanguageItem(string Id, string Name);

/// <summary>The user's settings, sent again after every change.</summary>
/// <param name="Theme">"system", "light" or "dark".</param>
/// <param name="Language">The user's own choice, or null to follow the desktop.</param>
/// <param name="Layout">"graphs", "bars", "boxes" or "tiles".</param>
/// <param name="StackSort">"status", "name" or "updates".</param>
/// <param name="WindowWidth">The window's last size, or 0. For a maximized one, the size it goes back to.</param>
public sealed record SettingsMessage(string Theme, string? Language, bool StartAtLogin, string Layout, bool ShowThisPc, bool ShowDocker,
    bool CheckImageUpdates, string StackSort, int WarnFromPercentFull, int WarnBelowFreeGigabytes, int WindowWidth, int WindowHeight,
    bool WindowMaximized) : Message;

// ── The list ────────────────────────────────────────────────────────────
/// <summary>All that the popup and Overview show, sent whenever something about it but the figures changes.</summary>
/// <param name="Tray">The tray icon's colour: "idle", "online" or "attention".</param>
/// <param name="StatusLine">What explains it.</param>
/// <param name="ServerCount">How many servers there are, not counting this computer.</param>
/// <param name="IsConfigUnreadable">True when the SSH config couldn't be read, so the list may be old.</param>
/// <param name="Available">The servers in the SSH config that aren't in the list yet.</param>
/// <param name="ConfigNames">Every name in the SSH config.</param>
public sealed record ListMessage(string Tray, string StatusLine, int ServerCount, bool IsConfigUnreadable, IReadOnlyList<ServerRow> Rows,
    IReadOnlyList<AttentionRow> Attention, IReadOnlyList<AvailableServer> Available, IReadOnlyList<string> ConfigNames) : Message;

/// <param name="State">"connecting", "online" or "failed".</param>
/// <param name="NeedsAttention">True when it should be online and isn't.</param>
/// <param name="StateLine">What stands in place of the figures while it isn't online, or null.</param>
/// <param name="Summary">What needs the user, in words, for a screen reader; empty for nothing.</param>
/// <param name="Note">The same under its name, for layouts with the figures beside it.</param>
/// <param name="Badges">The same beside its name, for layouts with the figures below it.</param>
/// <param name="Figures">CPU, memory, disk and network, or null while it isn't online.</param>
/// <param name="Edit">What the Edit dialog starts from, or null for this computer.</param>
public sealed record ServerRow(string Alias, bool IsThisPc, string Name, string State, string StateText, bool NeedsAttention, string? StateLine,
    string Summary, IReadOnlyList<Mark> Note, IReadOnlyList<Mark> Badges, IReadOnlyList<Figure>? Figures, EditStart? Edit);

/// <param name="Icon">"none", "problem", "update" or "disk".</param>
/// <param name="CanShorten">True for a text that gives way when there is no room.</param>
public sealed record Mark(string Icon, string Text, bool CanShorten);

/// <param name="Values">The last minute, oldest first, 0 to 100. For the bar layout one value per bar, the current one last.</param>
/// <inheritdoc cref="ServerFigure"/>
public sealed record Figure(double? Percent, string? PercentText, string? Rate, string? Details, IReadOnlyList<double> Values);

/// <param name="Alias">The server a click opens, or null for the list.</param>
/// <param name="Container">The container whose log can be opened, or null.</param>
public sealed record AttentionRow(string Id, string Title, string Detail, string? Alias, string? Container, IReadOnlyList<ActionItem> Actions);

public sealed record AvailableServer(string Alias, string Address);

/// <param name="Host">Its entry in the SSH config.</param>
/// <param name="AsksLinkSpeed">True when the form should have the link speed field.</param>
/// <param name="KeptNote">What to say about parts of the entry the form can't show, or null.</param>
public sealed record EditStart(SshHostSettings Host, bool CanEdit, string? DisplayName, int? LinkMegabits, bool AsksLinkSpeed, bool ShowDocker, string? StackFolders, string? KeptNote);

/// <summary>Something the user can have done to a container or stack.</summary>
/// <param name="Verb">"start", "stop", "restart", "recreate", "up", "down" or "remove".</param>
/// <param name="Confirm">What to ask first, or null to just do it.</param>
public sealed record ActionItem(string Verb, string Label, bool IsEnabled, Confirmation? Confirm);

public sealed record Confirmation(string Title, string Body, string Button);

/// <summary>A server's new figures. Only sent while a window shows them.</summary>
/// <param name="Cards">The same in detail when its page is open, otherwise null.</param>
/// <param name="Disks">Its disks when its page is open, otherwise null.</param>
/// <param name="Operations">What is being done to its containers, when its page is open and something is; otherwise null.</param>
public sealed record ReadingMessage(string Alias, IReadOnlyList<Figure> Figures, IReadOnlyList<Card>? Cards, IReadOnlyList<DiskRow>? Disks, IReadOnlyList<Operation>? Operations) : Message;

// ── A server's page ─────────────────────────────────────────────────────
/// <summary>The open server's page, sent whenever something about it but the figures changes.</summary>
/// <param name="Detail">Why it isn't read, or its system; empty for neither.</param>
/// <param name="Cards">CPU, memory, disk and network.</param>
/// <param name="Disks">Each disk by itself; empty where there is only one.</param>
/// <param name="AsksLinkSpeed">True when only the user can say how fast its network link is, and hasn't.</param>
/// <param name="Docker">Its containers, or null for no such section.</param>
/// <param name="Connection">Its entry in the SSH config, or null for this computer.</param>
public sealed record PageMessage(string Alias, bool IsThisPc, string Name, string State, string StateText, bool NeedsAttention, string Detail,
    IReadOnlyList<Card> Cards, IReadOnlyList<DiskRow> Disks, bool AsksLinkSpeed, IReadOnlyList<StorageRow> Storage, DockerSection? Docker, ConnectionSection? Connection) : Message;

/// <param name="Values">The filled line, oldest first.</param>
/// <inheritdoc cref="UsageDetail"/>
public sealed record Card(string Value, string? Level, string Caption, IReadOnlyList<double> Values, string? SecondCaption, IReadOnlyList<double> SecondValues, double Top);

/// <inheritdoc cref="DiskLine"/>
public sealed record DiskRow(string Id, string Name, string Detail, string Tip, double Percent, string PercentText, string Read, string Write,
    IReadOnlyList<double> Values, string Summary);

/// <param name="Icon">"folder" or "disk".</param>
/// <param name="Space">What is left, in words.</param>
public sealed record StorageRow(string Icon, string Path, int Percent, string PercentText, string Space, bool IsNearlyFull, string Summary);

/// <param name="Message">What to say in place of the stacks, or null.</param>
/// <param name="Note">What to say above them as well, or null.</param>
/// <param name="HasFilter">True when there is enough to search and filter.</param>
/// <param name="LooseOperations">What was done to stacks that aren't there any more.</param>
/// <param name="CheckedAt">When registries were last asked, in UTC, or null.</param>
/// <param name="ChecksNote">What to say about that instead, or null.</param>
/// <param name="CanCheck">True when the user can have them asked now.</param>
/// <param name="Updates">What can be updated, by stack.</param>
public sealed record DockerSection(string? Message, string? Note, bool HasFilter, IReadOnlyList<Operation> LooseOperations, IReadOnlyList<Stack> Stacks,
    bool HasContainers, DateTimeOffset? CheckedAt, string? ChecksNote, bool CanCheck, IReadOnlyList<UpdateGroup> Updates);

/// <param name="Id">The compose project, or empty for the containers without one.</param>
/// <param name="Folder">Where its compose files are, for a stack that is down; otherwise null.</param>
/// <param name="Heading">What stands above it when it is the first of its kind, or null.</param>
/// <param name="Icon">"none", "problem" or "update".</param>
/// <param name="StartsOpen">Whether it is open until the user says otherwise.</param>
public sealed record Stack(string Id, string Name, string? Folder, string? Heading, string Icon, string Summary, bool StartsOpen, IReadOnlyList<ActionItem> Actions,
    Operation? Operation, IReadOnlyList<Container> Containers);

public sealed record Container(string Id, string Name, string FullName, string Image, string StateText, bool HasProblem, bool HasUpdate, IReadOnlyList<ActionItem> Actions);

/// <param name="Stack">The stack it is done to; empty for containers without one.</param>
/// <param name="State">"waiting", "running", "done" or "failed".</param>
/// <param name="Text">What it is about and how it goes.</param>
/// <param name="Messages">What Docker had to say, or empty.</param>
/// <param name="CloseLabel">What the button that puts it away is called, or null when it can't be now.</param>
public sealed record Operation(string Stack, string State, string Text, IReadOnlyList<Step> Steps, string Messages, string? CloseLabel);

/// <param name="State">"busy", "done" or "failed".</param>
/// <param name="Percent">How far an image is, or null when unknown.</param>
public sealed record Step(string Name, bool IsImage, string State, string Text, double? Percent, string? PercentText);

public sealed record UpdateGroup(string Name, IReadOnlyList<UpdateItem> Items);

/// <param name="Containers">What to send back when it is picked.</param>
public sealed record UpdateItem(IReadOnlyList<string> Containers, string Title, string FullName, string Image, string? Note, bool CanPick, bool IsPicked);

/// <param name="Details">What the entry says, as label and value.</param>
/// <param name="Note">Why it can't be edited here, or null.</param>
public sealed record ConnectionSection(IReadOnlyList<Detail> Details, string FilePath, bool CanEdit, string? Note);

public sealed record Detail(string Label, string Value);

// ── Answers ─────────────────────────────────────────────────────────────
/// <summary>The answer to a request that has an id. What the request changed has been sent before it.</summary>
/// <param name="Error">Why it wasn't done, to show the user, or null when it was.</param>
public sealed record ReplyMessage(int Id, string? Error) : Message;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Message))]
internal sealed partial class MessageJson : JsonSerializerContext;
