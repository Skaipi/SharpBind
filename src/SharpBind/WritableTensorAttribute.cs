namespace SharpBind;

/// <summary>Require a writable C-contiguous buffer for an exported Tensor&lt;T&gt; parameter.</summary>
/// <remarks>The binding validates the buffer before calling managed code. The attribute
/// does not grant exclusive access or change the lifetime of the parameter.</remarks>
[AttributeUsage(AttributeTargets.Parameter, AllowMultiple = false, Inherited = false)]
public sealed class WritableTensorAttribute : Attribute { }
