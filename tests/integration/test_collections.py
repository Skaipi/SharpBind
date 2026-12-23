"""Native Python containers reconstructed from independent copied buffers."""

import ctypes as ct
import gc
import struct
import unittest
from collections.abc import Iterable, Mapping
from types import MappingProxyType
from typing import get_type_hints
from unittest.mock import patch

import sharpbind_fixture as fixture
from sharpbind_fixture import _bindings as bindings
from sharpbind_fixture._sharpbind import _collections
from sharpbind_fixture._sharpbind._result import _Result
from sharpbind_fixture._sharpbind._collections import (
    encode_collection,
    decode_collection,
)
from _support import method


class CollectionTests(unittest.TestCase):
    def test_payload_layout_in_both_directions(self):
        text = "🌍"
        cases = [
            (
                "CollectionsInt32",
                "list",
                [1, -2],
                struct.pack("<q", 2) + struct.pack("=ii", 1, -2),
            ),
            (
                "CollectionsBool",
                "list",
                [True, False],
                struct.pack("<q", 2) + b"\x01\x00",
            ),
            (
                "Collections",
                "texts",
                [None, text, ""],
                struct.pack("<qqq", 3, -1, 4) + text.encode() + struct.pack("<q", 0),
            ),
            (
                "CollectionsInt32",
                "dictionary",
                {"a": 4, "β": 5},
                struct.pack("<qq", 2, 1)
                + b"a"
                + struct.pack("<q", 2)
                + "β".encode()
                + struct.pack("=ii", 4, 5),
            ),
            (
                "Collections",
                "nested",
                {"x": [1, 2], "y": None},
                struct.pack("<qq", 2, 1)
                + b"x"
                + struct.pack("<q", 1)
                + b"y"
                + struct.pack("<q", 2)
                + struct.pack("=ii", 1, 2)
                + struct.pack("<q", -1),
            ),
        ]
        provider = bindings._provider.native
        for cls, name, value, expected in cases:
            with self.subTest(cls=cls, method=name):
                description = method(cls, name)
                spec = description["result"]
                encoded = encode_collection(value, spec)
                self.assertEqual(encoded, expected)
                buffer = (ct.c_uint8 * len(encoded)).from_buffer(encoded)
                result = _Result(spec)
                provider.call(
                    description["entry"], buffer, len(encoded), *result.arguments()
                )
                actual = ct.string_at(result.output, result.length.value)
                decoded = result.read(provider)
                self.assertEqual(actual, expected)
                self.assertEqual(decoded, value)

    def test_decoder_releases_views_with_a_retained_error_traceback(self):
        cases = [
            (
                method("CollectionsBool", "list")["result"],
                struct.pack("<q", 1) + b"\x02",
            ),
            (
                method("Collections", "texts")["result"],
                struct.pack("<qq", 1, 1) + b"\xff",
            ),
            (
                method("CollectionsInt32", "dictionary")["result"],
                struct.pack("<qq", 2, 1)
                + b"a"
                + struct.pack("<q", 1)
                + b"a"
                + struct.pack("=ii", 1, 2),
            ),
            (
                method("Collections", "dictionaries")["result"],
                struct.pack("<qq", 1, 2) + struct.pack("=ii", 1, 2) + b"\x02\x00",
            ),
            (
                method("CollectionsInt32", "list")["result"],
                struct.pack("<q", 0) + b"extra",
            ),
        ]
        for spec, data in cases:
            with self.subTest(kind=spec["kind"]):
                buffer = bytearray(data)
                retained = None
                try:
                    decode_collection(buffer, spec)
                except (RuntimeError, UnicodeDecodeError) as error:
                    retained = error
                self.assertIsNotNone(retained)
                # An unreleased view held by the traceback would prohibit resizing.
                buffer.extend(b"released")

    def test_successful_decoder_returns_independent_values_and_releases_views(self):
        spec = method("CollectionsInt32", "list")["result"]
        buffer = encode_collection([1, 2, 3], spec)
        result = decode_collection(buffer, spec)
        buffer[:] = b"replaced"
        self.assertEqual(result, [1, 2, 3])

    def test_sequence_iterators_are_materialized_once(self):
        self.assertEqual(fixture.CollectionsInt32.list(iter([3, 1, 2])), [3, 1, 2])

    def test_nested_count_cannot_shift_the_next_collection(self):
        class ChangingLength(list):
            calls = 0

            def __len__(self):
                self.calls += 1
                return 0 if self.calls == 1 else super().__len__()

        # If the header and the write check use different counts, the two
        # integers below can be mistaken for the next set's count.
        with self.assertRaisesRegex(ValueError, "changed size"):
            fixture.Collections.sets([ChangingLength([3, 0]), [17]])

    def test_nested_iterator_copies_each_item_before_requesting_the_next(self):
        def rows():
            row = []
            for item in (1, 2, 3):
                row[:] = [item]
                yield row

        self.assertEqual(fixture.Collections.sets(rows()), [{1}, {2}, {3}])

    def test_input_buffer_is_released_without_cyclic_gc(self):
        spec = method("CollectionsInt32", "list")["arguments"][0]["type"]
        encoded = encode_collection([1, 2], spec)
        enabled = gc.isenabled()
        gc.disable()
        try:
            with patch.object(_collections, "encode_collection", return_value=encoded):
                self.assertEqual(fixture.CollectionsInt32.list([1, 2]), [1, 2])
            # A ctypes array still exporting these bytes would prevent resizing.
            encoded.clear()
        finally:
            if enabled:
                gc.enable()

    def test_scalar_blocks_respect_remaining_byte_budget(self):
        class TooLarge:
            def __len__(self):
                return 7

            def __iter__(self):
                raise AssertionError("Oversized block should fail before iteration")

        spec = method("CollectionsInt32", "list")["result"]
        nested = method("Collections", "nested")["result"]
        with patch.object(_collections, "MANAGED_ARRAY_LIMIT", 32):
            self.assertEqual(len(encode_collection(range(6), spec)), 32)
            for items in (TooLarge(), iter(range(7))):
                with self.assertRaises(OverflowError):
                    encode_collection(items, spec)
            with self.assertRaises(OverflowError):
                encode_collection({"a": [1, 2]}, nested)

    def test_scalar_buffers_reconstruct_builtin_containers(self):
        cases = [
            ("Bool", [False, True]),
            ("Int8", [-128, 127]),
            ("UInt8", [0, 255]),
            ("Int16", [-32768, 32767]),
            ("UInt16", [0, 65535]),
            ("Int32", [-(2**31), 2**31 - 1]),
            ("UInt32", [0, 2**32 - 1]),
            ("Int64", [-(2**63), 2**63 - 1]),
            ("UInt64", [0, 2**64 - 1]),
            ("Float32", [-1.25, 3.5]),
            ("Float64", [-1.25, 3.5]),
        ]
        for suffix, values in cases:
            api = getattr(fixture, "Collections" + suffix)
            for method, source, expected_type in [
                (api.list, values, list),
                (api.dictionary, dict(zip(["a", "b"], values)), dict),
                (api.set, set(values), set),
            ]:
                with self.subTest(suffix=suffix, container=expected_type):
                    result = method(source)
                    self.assertIs(type(result), expected_type)
                    self.assertEqual(result, source)
                    self.assertIsNot(result, source)
                    self.assertEqual(method(expected_type()), expected_type())

    def test_parameter_nullability_uses_the_input_contract(self):
        self.assertEqual(fixture.Collections.allow_null_input(), [])
        self.assertEqual(fixture.Collections.allow_null_input(None), [])
        self.assertEqual(fixture.Collections.disallow_null_input([7]), [7])
        with self.assertRaises(TypeError):
            fixture.Collections.disallow_null_input(None)

    def test_collection_annotations_distinguish_inputs_from_results(self):
        nested = fixture.Collections.nested
        self.assertEqual(
            get_type_hints(nested),
            {
                "values": Mapping[str, Iterable[int] | None] | None,
                "return": dict[str, list[int] | None] | None,
            },
        )
        self.assertEqual(nested(MappingProxyType({"a": (1, 2)})), {"a": [1, 2]})
        self.assertEqual(
            get_type_hints(fixture.Collections.set_interface),
            {"values": Iterable[int], "return": set[int]},
        )

    def test_strings_and_nested_nullability(self):
        text = "żółć\0hello 🌍"
        for value in (None, [], ["", text, None]):
            self.assertEqual(fixture.Collections.texts(value), value)
        self.assertIsNone(fixture.Collections.texts())
        self.assertEqual(
            fixture.Collections.text_dictionary({text: None, "": text}),
            {text: None, "": text},
        )
        for value in (None, set(), {None, "", text}):
            self.assertEqual(fixture.Collections.text_set(value), value)
        for value in (None, {}, {text: [1, 2], "empty": [], "null": None}):
            self.assertEqual(fixture.Collections.nested(value), value)
        self.assertEqual(fixture.Collections.sets([{1, 2}, set()]), [{1, 2}, set()])
        self.assertEqual(
            fixture.Collections.dictionaries([{1: True}, {}]), [{1: True}, {}]
        )

    def test_collection_interfaces_and_sequence_order(self):
        source = [3, 1, 2, 1]
        for name in (
            "enumerable",
            "list_interface",
            "read_only_list",
            "collection_interface",
            "read_only_collection_interface",
            "queue",
            "stack",
            "linked_list",
            "collection",
            "read_only_collection",
        ):
            with self.subTest(collection=name):
                method = getattr(fixture.Collections, name)
                self.assertEqual(method(source), source)
                self.assertEqual(method([]), [])
        for name in ("set_interface", "read_only_set", "sorted_set"):
            with self.subTest(collection=name):
                self.assertEqual(
                    getattr(fixture.Collections, name)(source), set(source)
                )
        source = {3: "three", 1: "one"}
        for name in (
            "dictionary_interface",
            "read_only_dictionary_interface",
            "sorted_dictionary",
            "sorted_list",
            "read_only_dictionary",
        ):
            with self.subTest(collection=name):
                self.assertEqual(getattr(fixture.Collections, name)(source), source)
        self.assertEqual(list(fixture.Collections.sorted_dictionary(source)), [1, 3])

    def test_lists_are_independent_of_retained_managed_storage(self):
        source = [1, 2]
        with fixture.CollectionStore(source) as store:
            source.append(3)
            self.assertEqual(store.values(), [1, 2])
            first = store.values()
            first[0] = 99
            store.add(4)
            self.assertEqual(first, [99, 2])
            self.assertEqual(store.values(), [1, 2, 4])

    def test_collection_elements_use_checked_scalar_conversions(self):
        for method, value, error in [
            (fixture.CollectionsInt32.list, [2**31], OverflowError),
            (fixture.CollectionsInt32.set, [1.5], TypeError),
            (fixture.CollectionsUInt8.dictionary, {"a": -1}, OverflowError),
            (fixture.CollectionsBool.list, [2], ValueError),
            (fixture.CollectionsFloat32.list, [1e100], OverflowError),
            (fixture.Collections.required_texts, [None], TypeError),
            (fixture.CollectionsInt32.dictionary, {None: 1}, TypeError),
            (fixture.CollectionsInt32.list, None, TypeError),
            (fixture.CollectionsInt32.list, "123", TypeError),
            (fixture.CollectionsInt32.dictionary, [("a", 1)], TypeError),
        ]:
            with self.subTest(value=value), self.assertRaises(error):
                method(value)

    def test_non_null_result_contract_is_checked(self):
        for method in (
            fixture.Collections.invalid_result,
            fixture.Collections.invalid_element,
        ):
            with self.subTest(method=method), self.assertRaises(RuntimeError):
                method()

    def test_native_collection_reader_rejects_malformed_buffers(self):
        provider = bindings._provider.native
        method = next(
            method
            for method in bindings._provider.methods.values()
            if method["name"] == "list" and method["result"]["item"]["dtype"] == "int32"
        )
        for data in (
            b"",
            struct.pack("<q", -2),
            struct.pack("<q", 2**40),
            struct.pack("<q", 1),
            struct.pack("<q", 0) + b"extra",
        ):
            with self.subTest(data=data), self.assertRaises((RuntimeError, ValueError)):
                buffer = (ct.c_uint8 * len(data)).from_buffer_copy(data)
                result = _Result(method["result"])
                provider.call(method["entry"], buffer, len(data), *result.arguments())
            self.assertFalse(result.output)
            self.assertEqual(result.length.value, 0)
