using System.Runtime.CompilerServices;
using SharpBind.Interop;

namespace SharpBind;

/// <summary>Reads a tensor while its storage is retained. The view must not escape the callback.</summary>
public delegate TResult TensorReader<T, TResult>(scoped ReadOnlyTensorView<T> values) where T : unmanaged;

/// <summary>Writes a contiguous tensor while its storage is retained. The view must not escape the callback.</summary>
public delegate void TensorWriter<T>(scoped TensorView<T> values) where T : unmanaged;

/// <summary>
/// An independently disposable owner of fixed-size native CPU storage. Retain inputs before storing
/// them beyond an exported call. Returning an owner transfers its reference without copying elements.
/// </summary>
/// <remarks>
/// Callers synchronize element access. Finish direct accesses and borrows before disposing
/// or transferring this handle. Use Read or Write when the handle may close during a computation.
/// </remarks>
public unsafe partial class Tensor<T> : IDisposable where T : unmanaged
{
    // Protect ownership transitions.
    private readonly object gate = new();
    private TensorStorage<T>? storage;
    // NOTE: Available after disposal.
    private readonly TensorStorage<T> metadata;

    private Tensor(TensorStorage<T> storage) => metadata = storage;

    // Allocated tensors transfer their initial token here, including cleanup on construction failure.
    internal Tensor(TensorDescriptor descriptor)
    {
        try
        {
            metadata = new TensorStorage<T>(descriptor);
            storage = metadata;
        }
        catch
        {
            if (descriptor.Lease != null && descriptor.Release != null)
                descriptor.Release(descriptor.Lease);
            throw;
        }
    }

    internal static Tensor<T> Acquire(TensorDescriptor* descriptor, bool requireWritable = false)
    {
        if (descriptor == null) throw new ArgumentException("Missing tensor descriptor.");

        // Allocate everything before consuming the caller's ownership token.
        var owner = new TensorStorage<T>(*descriptor, requireWritable);
        var result = new Tensor<T>(owner) { storage = owner };
        descriptor->Lease = null;
        descriptor->Release = null;
        return result;
    }

    /// <summary>Element count.</summary>
    public long Length => metadata.Length;

    /// <summary>Immutable logical dimensions.</summary>
    public ReadOnlySpan<long> Shape => metadata.Shape;

    /// <summary>Immutable signed byte strides.</summary>
    public ReadOnlySpan<long> Strides => metadata.Strides;

    /// <summary>Whether the exporter allows writing.</summary>
    public bool IsReadOnly => metadata.IsReadOnly;

    /// <summary>Whether the elements have C-contiguous layout.</summary>
    public bool IsContiguous => metadata.IsContiguous;

    /// <summary>Whether this handle has been disposed or transferred.</summary>
    public bool IsDisposed => Volatile.Read(ref storage) is null;

    /// <summary>Create another independently disposable handle to the same storage.</summary>
    public Tensor<T> Retain()
    {
        lock (gate)
        {
            var owner = GetStorage();
            var result = new Tensor<T>(owner);
            owner.AddReference();
            result.storage = owner;
            return result;
        }
    }

    /// <summary>Access flattened logical elements. Writing requires writable, contiguous storage.</summary>
    public T this[long index]
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            var owner = GetStorage();
            T value = owner.IsContiguous
                ? *TensorLayout.ContiguousAddress(owner.Data, index, owner.Length)
                : owner.ReadStrided(index);
            // The finalizer belongs to this handle. A local storage reference alone
            // cannot keep its native allocation alive through the dereference.
            GC.KeepAlive(this);
            return value;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set
        {
            var owner = GetStorage();
            owner.CheckWritable();
            *TensorLayout.ContiguousAddress(owner.Data, index, owner.Length) = value;
            GC.KeepAlive(this);
        }
    }

    /// <summary>Borrow readable elements without taking a storage reference.</summary>
    /// <remarks>Keep this handle alive, undisposed and untransferred through the last use of
    /// the view and all derived spans, references and pointers.</remarks>
    public ReadOnlyTensorView<T> AsReadOnlyView() => GetStorage().ReadView();

    /// <summary>Borrow writable C-contiguous elements without taking a storage reference.</summary>
    /// <remarks>Keep this handle alive, undisposed and untransferred through the last use of
    /// the view and all derived spans, references and pointers. Synchronize shared writes yourself.</remarks>
    public TensorView<T> AsWritableView() => GetStorage().WriteView();

    /// <summary>Read through a borrowed view while a temporary reference keeps storage alive.</summary>
    public TResult Read<TResult>(TensorReader<T, TResult> reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var owner = RetainStorage();
        try { return reader(owner.ReadView()); }
        finally { owner.RemoveReference(); }
    }

    /// <summary>Write through a borrowed view while a temporary reference keeps storage alive.</summary>
    public void Write(TensorWriter<T> writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        var owner = RetainStorage();
        try { writer(owner.WriteView()); }
        finally { owner.RemoveReference(); }
    }

    // A callback can dispose this handle. Hold one reference for its duration,
    // without allocating a finalizable handle or invoking user code under gate.
    private TensorStorage<T> RetainStorage()
    {
        lock (gate)
        {
            var owner = GetStorage();
            owner.AddReference();
            return owner;
        }
    }

    internal TensorStorage<T> GetStorage() => storage ?? throw new ObjectDisposedException(nameof(Tensor<T>));

    internal TensorDescriptor DetachDescriptor()
    {
        lock (gate)
        {
            // Export can allocate and fail. Invalidate this handle only after a native
            // cleanup token has taken responsibility for its existing reference.
            var result = GetStorage().Export();
            storage = null;
            GC.SuppressFinalize(this);
            return result;
        }
    }

    /// <summary>Release this handle exactly once. Other handles and active callbacks remain valid.</summary>
    public void Dispose()
    {
        ReleaseReference();
        GC.SuppressFinalize(this);
    }

    private void ReleaseReference()
    {
        TensorStorage<T>? owner;
        lock (gate)
        {
            owner = storage;
            storage = null;
        }
        // A foreign release callback can run arbitrary cleanup; invoke it outside gate.
        owner?.RemoveReference();
    }

    /// <summary>Release an abandoned owner.</summary>
    ~Tensor()
    {
        if (storage is not null) ReleaseReference();
    }
}
