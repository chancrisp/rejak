"""Read only the string assignments in the four Jak1KernelTest assertions.

Reject new control flow and expressions instead of silently changing the reference.
The oracle is never provided to the compiler or to an executing Wasm instance.
"""
import json
from pathlib import Path
import re

CASES = ("Basic", "RunFunctionInProcess", "StateAndXmm", "ThrowXmm")
LITERAL = re.compile(r'"(?:[^"\\]|\\.)*"')
ASSIGN = re.compile(r'(std::string\s+expected\s*=|expected\s*\+=)\s*((?:"(?:[^"\\]|\\.)*"\s*)+);')


def expected(source: Path, arm64: bool = False) -> dict[str, str]:
    text = source.read_text(encoding="utf-8")
    result = {}
    for case in CASES:
        blocks = re.findall(rf"^TEST_F\(Jak1KernelTest, {case}\) \{{(.*?)^\}}", text, re.M | re.S)
        if len(blocks) != 1:
            raise ValueError(f"{source}: expected one {case} test")
        body = blocks[0]
        start = body.find("std::string expected")
        end = body.find("EXPECT_EQ(expected, result);", start)
        if not 0 <= start < end:
            raise ValueError(f"{case}: missing expected output or assertion")
        condition = "shared_compiler->compiler.instruction_set() == emitter::InstructionSet::ARM64"
        rest = body[start:end].strip().replace(f"if ({condition})", "if (is_arm64)")
        conditional = False
        pieces = []
        while rest:
            if rest.startswith("if (is_arm64) {") and not conditional:
                conditional = True
                rest = rest.removeprefix("if (is_arm64) {").strip()
            elif rest.startswith("}") and conditional:
                conditional = False
                rest = rest[1:].strip()
            else:
                match = ASSIGN.match(rest)
                if not match or match[1].startswith("std::") != (not pieces):
                    raise ValueError(f"{case}: unexpected assertion syntax near {rest[:70]!r}")
                part = "".join(json.loads(s) for s in LITERAL.findall(match[2]))
                if arm64 or not conditional:
                    pieces.append(part)
                rest = rest[match.end():].strip()
        if conditional or not pieces or not pieces[-1].endswith("\n"):
            raise ValueError(f"{case}: incomplete expected output")
        result[case] = "".join(pieces)
    return result
