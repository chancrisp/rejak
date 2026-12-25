"""Lower the kernel fixture's typed GOAL IR to freestanding C for LLVM wasm32.

Generate ordinary control flow between calls. A call saves its successor index in
a linear-memory frame, so returning to the browser never loses a caller's locals.
"""
import json
import struct

BUILTINS = {
    "format": "FORMAT", "set-to-run": "SET_TO_RUN", "name=": "NAME_EQUAL",
    "enter-state": "ENTER_STATE", "run-function-in-process": "INITIALIZE",
    "*nk-dead-pool*": "ADDRESS(dead_pool.fields)", "process": "ADDRESS(methods)",
    "*active-pool*": "ADDRESS(active_pool.fields)", "*dram-stack*": "0",
}
ENTRIES = {
    "Basic": "kernel-test", "RunFunctionInProcess": "kernel-test-2",
    "StateAndXmm": "state-test", "ThrowXmm": "throw-backup-test",
}


# Conditions after x86 UCOMISS. Unordered operands take ==, < and <=, not !=, > or >=.
FLOAT_BRANCHES = {
    "==": "!({a} < {b} || {a} > {b})", "!=": "{a} < {b} || {a} > {b}",
    "<": "!({a} >= {b})", "<=": "!({a} > {b})", ">": "{a} > {b}", ">=": "{a} >= {b}",
}


class Module:
    invoke = "invoke"
    packed_target = "(unsigned){}"

    def __init__(self, source):
        self.funcs = source["functions"]
        # Object bindings carry no profile. They are always x86.
        self.arm64 = source.get("profile", "x86") == "arm64"
        self.ids = {f["name"]: i for i, f in enumerate(self.funcs)}
        if len(self.ids) != len(self.funcs):
            raise ValueError("Duplicate function name")
        names = {op["name"] for f in self.funcs for op in f["code"] if op["op"] == "set"}
        self.globals = {name: f"globals[{i}]" for i, name in enumerate(sorted(names))}
        self.symbols = {}
        self.states = []

    def symbol(self, name):
        index = self.symbols.setdefault(name, len(self.symbols))
        return f"ADDRESS(symbol_{index})"

    def function(self, fn):
        code, bindings = fn["code"], fn["bindings"]
        labels = {op["target"] for op in code if "target" in op}
        resumes = {i+1 for i, op in enumerate(code) if op["op"] == "call"}
        if fn["params"] and (code[0]["op"] != "reset" or
                             code[0]["out"] != list(range(fn["params"]))):
            raise ValueError(f"Unsupported parameters in {fn['name']}")

        def reg(i):
            hw = bindings.get(str(i))
            if hw in ("r13", "x20"):
                return "p->pp"
            if hw in ("r15", "x22"):
                return "0"  # linear addresses already start at offset zero
            if hw in ("rsp", "sp"):
                return "(p->thread[STACK_TOP] - p->depth * 16u)"
            if hw and not hw.startswith(("xmm", "v")):
                raise ValueError(f"Unsupported hardware register {hw}")
            return f"f->r[{i}]"

        lines = [f"static void fn_{self.ids[fn['name']]}(Process* p, Frame* f) {{",
                 "  switch (f->pc) {", "    case 0: break;"]
        lines.extend(f"    case {i}: goto L{i};" for i in sorted(resumes))
        lines.extend(["    default: __builtin_trap();", "  }"])
        for i, op in enumerate(code):
            if i in labels or i in resumes:
                lines.append(f"L{i}: consume();")
            try:
                statement = self.statement(op, i, reg, fn["slots"])
            except (ValueError, KeyError, IndexError) as e:
                raise ValueError(f"{fn['name']} IR {i}: {op}") from e
            if statement:
                lines.append("  " + statement)
        if len(code) in resumes | labels:
            lines.append(f"L{len(code)}: consume();")
        # An early GOAL return writes the same result register, then branches
        # to the epilogue past IR_Return. Don't lose that result on fallthrough.
        results = {op["out"][0] for op in code if op["op"] == "return"}
        if len(results) > 1:
            raise ValueError(f"Multiple result registers in {fn['name']}")
        result = reg(results.pop()) if results else "0"
        width = "Word" if any(op.get("packed") for op in code if op["op"] == "return") else "uint64_t"
        lines.extend([f"  finish(p, ({width}){result});", "}"])
        return "\n".join(lines)

    def statement(self, op, i, reg, slots):
        kind = op["op"]
        src = [reg(r) for r in op["in"]]
        dest = op["out"]
        name = op.get("name")
        if kind in ("reset", "nop"):
            return ""  # parameters are set on push; special registers are explicit aliases
        if kind == "set":
            return f"{self.globals[name]} = (uint32_t){src[0]};"
        if kind == "store":
            return f"store((uint32_t){src[1]} + ({op['offset']}), {op['size']}, {src[0]});"
        if kind == "goto":
            return f"goto L{op['target']};"
        if kind == "branch":
            if op["cmp"] not in FLOAT_BRANCHES or (op["float"] and op["signed"]):
                raise ValueError("Unsupported comparison")
            if op["float"]:
                condition = FLOAT_BRANCHES[op["cmp"]]
                if self.arm64 and op["cmp"] in ("==", "!="):
                    condition = f"{{a}} {op['cmp']} {{b}}"  # FCMP clears Z on unordered
                condition = condition.format(a=f"as_float({src[0]})", b=f"as_float({src[1]})")
                return f"if ({condition}) goto L{op['target']};"
            cast = "(int64_t)" if op["signed"] else "(uint64_t)"
            return f"if ({cast}{src[0]} {op['cmp']} {cast}{src[1]}) goto L{op['target']};"
        if kind == "call":
            if "packed_args" in op:
                args = ", ".join(v if packed else f"(uint64_t){v}"
                                 for v, packed in zip(src[1:], op["packed_args"], strict=True)) or "0"
                target = self.packed_target.format(src[0])
                return (f"f->pc = {i + 1}; push_packed(p, {target}, {dest[1]}, "
                        f"(Word[]){{{args}}}, {len(src) - 1}); return;")
            args = ", ".join(f"(uint64_t){v}" for v in src[1:]) or "0"
            return (f"f->pc = {i + 1}; {self.invoke}(p, f, (unsigned){src[0]}, {dest[1]}, "
                    f"(uint64_t[]){{{args}}}, {len(src) - 1}); return;")
        if kind == "get":
            if "gkernel/" + name in self.ids:
                value = f"FIRST_FUNCTION + {self.ids['gkernel/' + name]}"
            else:
                value = self.globals[name] if name in self.globals else BUILTINS[name]
            if op["signed"]:
                value = f"(uint64_t)(int32_t){value}"
        elif kind in ("move", "return"):
            value = src[0]
            if "truncate" in op:
                if op["truncate"] not in (32, 64) or "sign_extend" in op:
                    raise ValueError("Unsupported move width")
                value = f"(uint{op['truncate']}_t){value}"
            if "sign_extend" in op:  # an FPR's bits moved into a GPR
                if op["sign_extend"] != 32:
                    raise ValueError("Unsupported move")
                value = f"(uint64_t)(int32_t){value}"
        elif kind == "symbol":
            value = self.symbol(name)
        elif kind == "string":
            value = f"ADDRESS({json.dumps(op['text'])})"
        elif kind == "function":
            value = f"FIRST_FUNCTION + {self.ids[name]}"
        elif kind == "const":
            value = f"{op['value']}ULL"
        elif kind == "float":
            value = str(int.from_bytes(struct.pack("<f", op["value"]), "little")) + "u"
        elif kind == "stack" and 0 <= op["slot"] < slots:
            value = f"ADDRESS(&f->stack[{op['slot']}])"
        elif kind == "state":
            if op["size"] != 32 or [a for a, _ in op["fields"]] != list(range(0, 32, 4)):
                raise ValueError("Unexpected state layout")
            value = f"ADDRESS(states[{len(self.states)}])"
            self.states.append([self.symbol(s) for _, s in op["fields"]])
        elif kind == "load":
            value = f"load((uint32_t){src[0]} + ({op['offset']}), {op['size']}, {int(op['signed'])})"
        elif kind in ("add", "sub", "and", "or", "xor", "mul64"):
            operator = {"add": "+", "sub": "-", "and": "&", "or": "|", "xor": "^", "mul64": "*"}[kind]
            value = f"(uint64_t){src[0]} {operator} (uint64_t){src[1]}"
        elif kind == "not":
            value = f"~(uint64_t){src[0]}"
        elif kind == "mul32":
            # The low 32 bits of the product are sign-extended on the PS2.
            value = f"(uint64_t)(int32_t)((uint32_t){src[0]} * (uint32_t){src[1]})"
        elif kind == "div32":
            value = f"divide32((int32_t){src[0]}, (int32_t){src[1]})"
        elif kind in ("shlv", "sarv", "shrv", "shl", "sar", "shr"):
            # Both targets use the low six bits of the count for a 64-bit shift.
            cast = "int64_t" if kind.startswith("sar") else "uint64_t"
            operator = "<<" if kind.startswith("shl") else ">>"
            amount = src[1] if kind.endswith("v") else op["amount"]
            value = f"(uint64_t)(({cast}){src[0]} {operator} ((uint64_t){amount} & 63u))"
        elif kind == "xor128":
            value = f"(Word){src[0]} ^ (Word){src[1]}"
        elif kind == "pcpyld":
            value = f"((Word){src[0]} << 64) | (uint64_t){src[1]}"
        elif kind == "pcpyud":
            value = f"((Word){src[0]} >> 64) | (((Word){src[1]} >> 64) << 64)"
        elif kind == "fsqrt":
            value = f"as_bits(__builtin_elementwise_sqrt(as_float({src[0]})))"
        elif kind == "i2f":
            value = f"as_bits((float)(int32_t){src[0]})"
        elif kind == "f2i":
            # Truncate. Check the range first, since C and Wasm don't define the rest.
            # CVTTSS2SI gives INT32_MIN for anything invalid. FCVTZS saturates, with NaN as 0.
            x = f"as_float({src[0]})"
            invalid = (f"{x} >= 0x1p31f ? INT32_MAX : {x} < 0 ? INT32_MIN : 0"
                       if self.arm64 else "INT32_MIN")
            value = (f"(uint64_t)(int64_t)({x} >= -0x1p31f && {x} < 0x1p31f"
                     f" ? (int32_t){x} : {invalid})")
        elif kind in ("fadd", "fsub", "fmul", "fdiv"):
            operator = {"fadd": "+", "fsub": "-", "fmul": "*", "fdiv": "/"}[kind]
            value = f"as_bits(as_float({src[0]}) {operator} as_float({src[1]}))"
        else:
            raise ValueError(f"Unsupported IR {op}")
        return f"{reg(dest[0])} = {value};"

    def generate(self):
        functions = [self.function(f) for f in self.funcs]
        false = self.symbol("#f")
        true = self.symbol("#t")
        symbols = [f"static const char symbol_{idx}[] = {json.dumps(name)};"
                   for name, idx in self.symbols.items()]
        output = [f"#define FN_COUNT {len(functions)}",
                  f"#define REG_COUNT {max(8, *(f['registers'] for f in self.funcs))}",
                  f"#define STACK_SLOTS {max(1, *(f['slots'] for f in self.funcs))}",
                  '#include "runtime.h"', *symbols,
                  f"static uint32_t globals[{len(self.globals)}], states[{len(self.states)}][8];",
                  *functions, "static void (*const functions[])(Process*, Frame*) = {",
                  ", ".join(f"fn_{i}" for i in range(len(functions))), "};",
                  "EXPORT(start) void start(unsigned index) {",
                  f"  CHECK(!started && index < {len(ENTRIES)});",
                  "  started = allocated = 1; budget = 100000;",
                  "  methods[METHOD_GET] = GET_PROCESS; methods[METHOD_ACTIVATE] = ACTIVATE;",
                  "  methods[METHOD_DEACTIVATE] = DEACTIVATE; dead_pool.type = ADDRESS(methods);",
                  f"  false_symbol = {false}; true_symbol = {true};",
                  "  active_pool.fields[MASK] = 1u << 8;",
                  "  active_pool.fields[CHILD] = false_symbol;"]
        for i, fields in enumerate(self.states):
            for j, value in enumerate(fields):
                output.append(f"  states[{i}][{j}] = {value};")
        entries = ", ".join(self.globals[name] for name in ENTRIES.values())
        output.extend(["  Process* root = &pool[0];",
                       f"  push(root, FIRST_FUNCTION + {self.ids['top-level']}, 0, 0, 0);",
                       "  drive(root);",
                       f"  unsigned entries[] = {{{entries}}};",
                       "  push(root, entries[index], 0, 0, 0);",
                       "  drive(root);",
                       '  goal_format("~D~%", (uint64_t[]){(uint64_t)root->result}, 1);', "}"])
        return "\n".join(output) + "\n"
