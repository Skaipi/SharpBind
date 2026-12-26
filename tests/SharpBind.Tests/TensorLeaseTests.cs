using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SharpBind;
using SharpBind.Interop;

namespace SharpBind.Tests;

[TestClass]
public class TensorLeaseTests
{
    [TestMethod]
    public void ParallelWorkersCanPartitionWritesAndUseAtomicsOnSharedElements()
    {
        const int rows = 16, columns = 4096;
        using var source = Tensor<long>.Allocate(rows, columns);
        using var data = source.Retain();
        source.Dispose();
        using var counters = Tensor<long>.Allocate(1);

        Parallel.For(0, rows, row =>
        {
            long start = row * columns;
            var view = data.AsWritableView();
            var shared = counters.AsWritableView();
            for (long i = start; i < start + columns; i++)
            {
                data[i] = i;
                view[i]++;
                Interlocked.Increment(ref shared[0]);
            }
        });

        Assert.AreEqual(data.Length, counters[0]);
        var read = data.AsReadOnlyView();
        for (long i = 0; i < data.Length; i++)
            Assert.AreEqual(i + 1, read[i]);

        long[] sums = new long[4];
        Parallel.For(0, sums.Length, worker =>
        {
            long total = 0;
            for (long i = 0; i < data.Length; i++) total += data[i];
            sums[worker] = total;
        });
        foreach (long sum in sums) Assert.AreEqual(data.Length * (data.Length + 1) / 2, sum);
    }

    [TestMethod]
    public unsafe void BorrowedViewsFollowSignedStridesAndLongLogicalIndices()
    {
        double* data = stackalloc double[] { 1, 2, 3 };
        long* shape = stackalloc long[] { (long)int.MaxValue + 1, 3 };
        long* strides = stackalloc long[] { 0, -8 };
        int references = 1;
        var descriptor = Descriptor(data + 2, shape, strides, &references);
        using var tensor = TensorInterop.Acquire<double>(&descriptor);
        var view = tensor.AsReadOnlyView();
        Assert.AreEqual(3.0, tensor[0]);
        Assert.AreEqual(2.0, tensor[tensor.Length - 2]);
        Assert.AreEqual(1.0, view[view.Length - 1]);
        Assert.ThrowsException<IndexOutOfRangeException>(() => _ = tensor[tensor.Length]);
        Assert.ThrowsException<IndexOutOfRangeException>(() => _ = tensor.AsReadOnlyView()[-1]);
        Assert.ThrowsException<InvalidOperationException>(() => tensor.AsReadOnlyView().AsSpan());
        Assert.ThrowsException<InvalidOperationException>(() => tensor.AsWritableView());
        Assert.ThrowsException<InvalidOperationException>(() => tensor[0] = 4);
        Assert.ThrowsException<InvalidOperationException>(() => tensor.Write(Fixture.Tensors.Increment));
        tensor.Dispose();
        Assert.AreEqual(1, references);
    }

    [TestMethod]
    public unsafe void WritableAcquisitionRejectsInvalidStorageBeforeTakingOwnership()
    {
        double* data = stackalloc double[] { 1, 2, 3, 4 };
        long* shape = stackalloc long[] { 2, 2 };
        long* strides = stackalloc long[] { 16, 8 };
        int references = 1;
        var descriptor = Descriptor(data, shape, strides, &references);
        var pointer = &descriptor;
        descriptor.Flags = 0;
        Assert.ThrowsException<ArgumentException>(() => TensorInterop.AcquireWritable<double>(pointer));
        descriptor.Flags = 1;
        strides[0] = 0;
        Assert.ThrowsException<ArgumentException>(() => TensorInterop.AcquireWritable<double>(pointer));
        Assert.IsTrue(descriptor.Lease != null && descriptor.Release != null);
        Assert.AreEqual(2, references);

        strides[0] = 16;
        using (var tensor = TensorInterop.AcquireWritable<double>(pointer))
        {
            Assert.IsTrue(descriptor.Lease == null && descriptor.Release == null);
            tensor.AsWritableView().AsSpan()[3] = 9;
            Assert.AreEqual(9.0, data[3]);
            Assert.AreEqual(9.0, tensor.AsReadOnlyView()[3]);
        }
        Assert.AreEqual(1, references);
    }

    [TestMethod]
    public unsafe void ConcurrentRetainAndDisposeDoNotInvalidateIndependentHandles()
    {
        double* data = stackalloc double[] { 3 };
        long* shape = stackalloc long[] { 1, 1 };
        long* strides = stackalloc long[] { 8, 8 };
        int references = 1;
        var descriptor = Descriptor(data, shape, strides, &references);
        using var source = TensorInterop.Acquire<double>(&descriptor);
        Parallel.For(0, 1000, _ =>
        {
            using var lease = source.Retain();
            using var copy = lease.Retain();
            lease.Dispose();
            Assert.AreEqual(3.0, copy[0]);
        });
        Assert.AreEqual(3.0, source[0]);
        source.Dispose();
        Assert.AreEqual(1, references);
    }

    [TestMethod]
    public unsafe void NativeOwnerReleasesExactlyOnceAndMetadataIsCopied()
    {
        double* data = stackalloc double[] { 1, 2, 3, 4 };
        long* shape = stackalloc long[] { 2, 2 };
        long* strides = stackalloc long[] { 16, 8 };
        int references = 1;
        var descriptor = Descriptor(data, shape, strides, &references);
        using var first = TensorInterop.Acquire<double>(&descriptor);
        using var second = first.Retain();
        Assert.AreEqual(2, references);
        shape[0] = 99;
        strides[0] = 0;
        first.Dispose();
        first.Dispose();
        Assert.IsTrue(first.IsDisposed);
        Assert.IsFalse(second.IsDisposed);
        Assert.AreEqual(4L, first.Length);
        CollectionAssert.AreEqual(new long[] { 2, 2 }, second.Shape.ToArray());
        CollectionAssert.AreEqual(new long[] { 16, 8 }, second.Strides.ToArray());
        Assert.ThrowsException<ObjectDisposedException>(() => first.Retain());
        Assert.ThrowsException<ObjectDisposedException>(() => _ = first[0]);
        Assert.ThrowsException<ObjectDisposedException>(() => first.Read(Fixture.Tensors.SumView));
        Assert.AreEqual(10.0, second.Read(Fixture.Tensors.SumView));
        second.Write(Fixture.Tensors.Increment);
        Assert.AreEqual(2.0, data[0]);
        data[1] = 10;
        Assert.AreEqual(10.0, second[1]);
        second[0] = 20;
        Assert.AreEqual(39.0, second.Read(Fixture.Tensors.SumContiguous));
        Assert.AreEqual(2, references);
        second.Dispose();
        second.Dispose();
        Assert.AreEqual(1, references);
    }

    [TestMethod]
    public void RepeatedCallbacksDoNotAllocateHandlesPerCall()
    {
        using var data = Tensor<double>.Allocate(1);
        TensorReader<double, double> read = static view => view[0];
        TensorWriter<double> write = static view => view[0]++;
        data.Write(write);
        Assert.AreEqual(1.0, data.Read(read));

        const int iterations = 4096;
        long before = GC.GetAllocatedBytesForCurrentThread();
        double result = 0;
        for (int i = 0; i < iterations; i++)
        {
            data.Write(write);
            result = data.Read(read);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.AreEqual(iterations + 1.0, result);
        // Allow one-off runtime initialization but less than one byte per iteration.
        Assert.IsTrue(allocated < iterations, $"Allocated {allocated} bytes for {iterations} callback pairs.");
    }

    [TestMethod]
    public unsafe void NativeCallbackKeepsOwnerAliveThroughDisposalAndExceptions()
    {
        double* data = stackalloc double[] { 1, 2, 3, 4 };
        long* shape = stackalloc long[] { 2, 2 };
        long* strides = stackalloc long[] { 16, 8 };
        int* references = stackalloc int[] { 1 };
        var descriptor = Descriptor(data, shape, strides, references);
        using var lease = TensorInterop.Acquire<double>(&descriptor);
        Assert.ThrowsException<InvalidOperationException>(() => lease.Read<double>(view =>
        {
            Task.Run(lease.Dispose).GetAwaiter().GetResult();
            Assert.AreEqual(2, *references);
            Assert.AreEqual(10.0, Fixture.Tensors.SumView(view));
            throw new InvalidOperationException("callback failure");
        }));
        Assert.AreEqual(1, *references);

        descriptor = Descriptor(data, shape, strides, references);
        using var writable = TensorInterop.Acquire<double>(&descriptor);
        writable.Write(view => { writable.Dispose(); view[0] = 42; });
        Assert.AreEqual(42.0, data[0]);
        Assert.AreEqual(1, *references);
    }

    [TestMethod]
    public void BorrowedMemoryExpiresWithItsHandle()
    {
        var tensor = Tensor<double>.FromArray([1, 2, 3]);
        var borrowed = tensor.Memory.Slice(1);
        using var retained = tensor.Retain();
        tensor.Dispose();
        Assert.ThrowsException<ObjectDisposedException>(() => _ = borrowed.Span.Length);
        Assert.ThrowsException<ObjectDisposedException>(() => _ = tensor.Memory);
        CollectionAssert.AreEqual(new double[] { 1, 2, 3 }, retained.Memory.ToArray());
    }

    [TestMethod]
    public unsafe void MemoryLeaseAndPinRetainForeignStorageIndependently()
    {
        double* data = stackalloc double[] { 1, 2, 3, 4 };
        long* shape = stackalloc long[] { 2, 2 };
        long* strides = stackalloc long[] { 16, 8 };
        int references = 1;
        var descriptor = Descriptor(data, shape, strides, &references);
        using var lease = TensorInterop.Acquire<double>(&descriptor);
        using var memory = lease.Retain();
        var slice = memory.Memory.Slice(2, 2);
        lease.Dispose();
        Assert.AreEqual(3.0, slice.Span[0]);
        data[2] = 30;
        Assert.AreEqual(30.0, slice.Span[0]);

        using (var pin = slice.Pin())
        {
            memory.Dispose();
            memory.Dispose();
            Assert.AreEqual(2, references);
            Assert.AreEqual((nint)(data + 2), (nint)pin.Pointer);
            Assert.AreEqual(30.0, *(double*)pin.Pointer);
            Assert.ThrowsException<ObjectDisposedException>(() => _ = memory.Memory.Length);
            Assert.ThrowsException<ObjectDisposedException>(() => _ = slice.Span.Length);
            Assert.ThrowsException<ObjectDisposedException>(() => slice.Pin());
        }
        Assert.AreEqual(1, references);
    }

    [TestMethod]
    public unsafe void MemoryLeaseRejectsStridedAndOversizedStorageWithoutLeakingOwner()
    {
        double* data = stackalloc double[] { 1, 2, 3, 4 };
        long* shape = stackalloc long[] { 2, 1 };
        long* strides = stackalloc long[] { 16, 8 };
        int references = 1;
        var descriptor = Descriptor(data, shape, strides, &references);
        using (var strided = TensorInterop.Acquire<double>(&descriptor))
        {
            Assert.ThrowsException<InvalidOperationException>(() => _ = strided.Memory);
            Assert.AreEqual(2, references);
        }
        Assert.AreEqual(1, references);

        shape[0] = (long)int.MaxValue + 1;
        strides[0] = 8;
        descriptor = Descriptor(data, shape, strides, &references);
        using (var oversized = TensorInterop.Acquire<double>(&descriptor))
        {
            Assert.ThrowsException<OverflowException>(() => _ = oversized.Memory);
            Assert.AreEqual(shape[0], oversized.AsReadOnlyView().Length);
            Assert.AreEqual(shape[0], oversized.AsWritableView().Length);
            Assert.ThrowsException<OverflowException>(() => oversized.AsReadOnlyView().AsSpan());
            Assert.ThrowsException<OverflowException>(() => oversized.AsWritableView().AsSpan());
            Assert.AreEqual(2, references);
        }
        Assert.AreEqual(1, references);
    }

    [TestMethod]
    public unsafe void InvalidNativeTensorLeavesOwnershipWithCaller()
    {
        double* data = stackalloc double[] { 1, 2, 3, 4 };
        long* shape = stackalloc long[] { 2, 2 };
        long* strides = stackalloc long[] { 16, 8 };
        int references = 1;
        for (int fault = 0; fault < 8; fault++)
        {
            var original = Descriptor(data, shape, strides, &references);
            var invalid = original;
            switch (fault)
            {
                case 0: invalid.Size = 0; break;
                case 1: invalid.Lease = null; break;
                case 2: invalid.Release = null; break;
                case 3: invalid.Dtype = 1; break;
                case 4: invalid.DeviceType = 2; break;
                case 5: invalid.Flags = 8; break;
                case 6: invalid.Rank = 33; break;
                case 7: invalid.Shape = null; break;
            }
            bool rejected = false;
            try
            {
                using var lease = TensorInterop.Acquire<double>(&invalid);
            }
            catch (Exception error) when (error is ArgumentException or NotSupportedException)
            {
                rejected = true;
            }
            finally
            {
                original.Release(original.Lease);
            }
            Assert.IsTrue(rejected, $"Fault {fault}");
            Assert.AreEqual(1, references);
        }
    }

    [TestMethod]
    public unsafe void TensorOwnersMoveThroughImportAndExportWithoutCopying()
    {
        double* data = stackalloc double[] { 1, 2, 3, 4 };
        long* shape = stackalloc long[] { 2, 2 };
        long* strides = stackalloc long[] { 16, 8 };
        int references = 1;
        var descriptor = Descriptor(data, shape, strides, &references);
        using var input = TensorInterop.Acquire<double>(&descriptor);
        Assert.IsTrue(descriptor.Lease == null && descriptor.Release == null);
        using var retained = input.Retain();
        var output = TensorInterop.Detach(input);
        Assert.IsTrue(input.IsDisposed);
        Assert.ThrowsException<ObjectDisposedException>(() => input.AsReadOnlyView());
        Assert.ThrowsException<ObjectDisposedException>(() => input.AsWritableView());
        Assert.AreEqual(4L, input.Length);
        using var roundTrip = TensorInterop.Acquire<double>(&output);
        Assert.IsTrue(output.Lease == null && output.Release == null);
        retained.Dispose();
        data[1] = 20;
        Assert.AreEqual(28.0, roundTrip.Read(Fixture.Tensors.SumContiguous));
        Assert.AreEqual(2, references);
        roundTrip.Dispose();
        Assert.AreEqual(1, references);
    }

    private static unsafe TensorDescriptor Descriptor(double* data, long* shape, long* strides, int* references)
    {
        // The producer keeps its own reference and exports one independently owned token.
        Interlocked.Increment(ref *references);
        return new()
        {
            Size = (uint)sizeof(TensorDescriptor),
            Lease = references,
            Release = &Release,
            Data = data,
            Dtype = 10,
            Rank = 2,
            Shape = shape,
            Strides = strides,
            DeviceType = 1,
            Flags = 1
        };
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void Release(void* context) => Interlocked.Decrement(ref *(int*)context);
}
