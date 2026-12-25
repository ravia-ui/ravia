namespace Ravia.Host;

/// <summary>A scene that hands its window's mouse capture to its components.</summary>
internal interface IRelativePointerScene
{
    void AttachRelativePointer(IRelativePointer? provider);
}

public sealed partial class ComponentScene<TRoot> : IRelativePointerScene
{
    void IRelativePointerScene.AttachRelativePointer(IRelativePointer? provider) => _host.RelativePointer = provider;
}
