"""Copied collection buffers, shared with Interop/CollectionCodecs.cs.

Counts and UTF-8 byte lengths are little-endian int64 (-1 denotes null).
Scalar blocks use native byte order and fixed ABI widths. Dictionaries store
one key block followed by one value block; other containers store one item block.
"""

import array
import struct
from collections.abc import Mapping
from contextlib import contextmanager
from itertools import islice

from ._conversion import MANAGED_ARRAY_LIMIT, _checked_scalar

_FORMATS = {
    "bool": "B",
    "int8": "b",
    "uint8": "B",
    "int16": "h",
    "uint16": "H",
    "int32": "i",
    "uint32": "I",
    "int64": "q",
    "uint64": "Q",
    "float32": "f",
    "float64": "d",
}


def encode_collection(value, spec):
    output = bytearray()
    _write(value, spec, output)
    return output


def _minimum_size(spec):
    if spec["kind"] == "scalar":
        return struct.calcsize("=" + _FORMATS[spec["dtype"]])
    return 8  # Every string or nested collection starts with a length.


def _write_count(output, count, item_size=1):
    if len(output) + 8 + max(count, 0) * item_size > MANAGED_ARRAY_LIMIT:
        raise OverflowError("Collection buffer exceeds managed array limits")
    output.extend(struct.pack("<q", count))


def _write(value, spec, output):
    if value is None:
        if not spec["nullable"]:
            raise TypeError("None violates this collection's non-null contract")
        _write_count(output, -1)
    elif spec["kind"] == "string":
        if not isinstance(value, str):
            raise TypeError("Expected a string")
        data = value.encode("utf-8")
        _write_count(output, len(data))
        output.extend(data)
    elif spec["kind"] == "dictionary":
        if not isinstance(value, Mapping):
            raise TypeError("Expected a mapping")
        count = len(value)
        entry_size = _minimum_size(spec["key"]) + _minimum_size(spec["item"])
        _write_count(output, count, entry_size)
        # Snapshot pairs once so both columns use the same enumeration order.
        pairs = list(islice(value.items(), count + 1))
        if len(pairs) != count:
            raise ValueError("Collection changed size during encoding")
        _write_many((key for key, _ in pairs), spec["key"], output, count)
        _write_many((item for _, item in pairs), spec["item"], output, count)
    else:
        if isinstance(value, (str, bytes, bytearray, Mapping)):
            raise TypeError("Expected a collection of items")
        try:
            count = len(value)
        except TypeError:
            count = None
        # For a one-pass iterable, fill in the count after encoding its items.
        header = len(output)
        _write_count(output, count or 0, _minimum_size(spec["item"]))
        written = _write_many(value, spec["item"], output, count)
        if count is None:
            struct.pack_into("<q", output, header, written)


def _write_many(items, spec, output, count):
    if spec["kind"] == "scalar":
        # Variable-width dictionary keys may have consumed additional space.
        capacity = (MANAGED_ARRAY_LIMIT - len(output)) // _minimum_size(spec)
        if count is not None and count > capacity:
            raise OverflowError("Collection buffer exceeds managed array limits")
        # Read at most one extra item to detect growth or an oversized iterator.
        limit = capacity if count is None else count
        block = array.array(
            _FORMATS[spec["dtype"]],
            (_checked_scalar(item, spec) for item in islice(items, limit + 1)),
        )
        written = len(block)
        if written > capacity:
            raise OverflowError("Collection buffer exceeds managed array limits")
        # Extend from the existing buffer, without a full-size tobytes() copy.
        with memoryview(block) as view, view.cast("B") as data:
            output.extend(data)
    else:
        written = 0
        for item in items:
            if written == count:
                raise ValueError("Collection changed size during encoding")
            _write(item, spec, output)
            written += 1
    if count is not None and written != count:
        raise ValueError("Collection changed size during encoding")
    return written


class _Reader:
    def __init__(self, data):
        # ctypes exposes formats such as '<B'. Normalize to a byte view before
        # casting scalar blocks, without copying any of the underlying storage.
        with memoryview(data) as view:
            self.data = view.cast("B")
        self.position = 0

    def take(self, length):
        if length < 0 or length > len(self.data) - self.position:
            raise RuntimeError("Truncated copied collection buffer")
        start = self.position
        self.position += length
        return self.data[start : self.position]

    def read(self, spec):
        # Counts do not need their own exported view. Read from the parent buffer
        # directly; only variable-length and scalar blocks create bounded views.
        if len(self.data) - self.position < 8:
            raise RuntimeError("Truncated copied collection buffer")
        count = struct.unpack_from("<q", self.data, self.position)[0]
        self.position += 8
        if count == -1 and spec["nullable"]:
            return None
        if count < 0 or count > MANAGED_ARRAY_LIMIT:
            raise RuntimeError("Invalid copied collection length")
        kind = spec["kind"]
        if kind == "string":
            with self.take(count) as data:
                return str(data, "utf-8")
        if kind == "dictionary":
            with self.values(count, spec["key"]) as keys, self.values(
                count, spec["item"]
            ) as values:
                result = dict(zip(keys, values))
            if len(result) != count:
                raise RuntimeError("Copied dictionary contains duplicate Python keys")
            return result
        return self.read_many(count, spec["item"], set if kind == "set" else list)

    @contextmanager
    def values(self, count, spec):
        if spec["kind"] == "scalar":
            format = _FORMATS[spec["dtype"]]
            with self.take(count * struct.calcsize("=" + format)) as block:
                if spec["dtype"] == "bool":
                    if any(item > 1 for item in block):
                        raise RuntimeError("Invalid copied Boolean value")
                    format = "?"
                with block.cast(format) as items:
                    yield items
        else:
            yield self.read_many(count, spec)

    def read_many(self, count, spec, container=list):
        if spec["kind"] == "scalar":
            with self.values(count, spec) as items:
                return items.tolist() if container is list else container(items)
        if count > (len(self.data) - self.position) // 8:
            raise RuntimeError("Truncated copied collection buffer")
        return container(self.read(spec) for _ in range(count))


def decode_collection(data, spec):
    reader = _Reader(data)
    # The input may view a native allocation. Release every view on success and
    # failure, including when the caller retains a decoding exception traceback.
    del data
    try:
        result = reader.read(spec)
        if reader.position != len(reader.data):
            raise RuntimeError("Trailing copied collection data")
        return result
    finally:
        reader.data.release()
