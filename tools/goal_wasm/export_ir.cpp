// Capture a small, typed subset of GOAL IR before assigning hardware registers.
// The native build is only a front end. No game process or compiler listener is started.
#include <algorithm>
#include <fstream>
#include <iostream>
#include <map>
#include <set>

#include "common/util/FileUtil.h"
#include "common/util/json_util.h"

#include "goalc/compiler/Compiler.h"
#include "goalc/compiler/IR.h"

namespace {
constexpr const char* kernel_units[] = {"gcommon",  "gstring-h", "gkernel-h", "gkernel",
                                        "pskernel", "gstring",   "dgo-h",     "gstate"};

json instruction(IR& ir) {
  auto operands = ir.to_rai();
  json op = {{"in", json::array()}, {"out", json::array()}};
  for (auto& reg : operands.read) {
    op["in"].push_back(reg.id);
  }
  for (auto& reg : operands.write) {
    op["out"].push_back(reg.id);
  }
  const auto is_packed = [](const IRegister& reg) {
    return reg.reg_class == RegClass::INT_128 || reg.reg_class == RegClass::VECTOR_FLOAT;
  };
  if (auto* value = dynamic_cast<IR_LoadConstant64*>(&ir)) {
    op["op"] = "const";
    op["value"] = value->value();
  } else if (auto* get = dynamic_cast<IR_GetSymbolValue*>(&ir)) {
    op["op"] = "get";
    op["name"] = get->symbol();
    op["signed"] = get->sign_extend();
  } else if (auto* set = dynamic_cast<IR_SetSymbolValue*>(&ir)) {
    op["op"] = "set";
    op["name"] = set->symbol();
  } else if (auto* sym = dynamic_cast<IR_LoadSymbolPointer*>(&ir)) {
    op["op"] = "symbol";
    op["name"] = sym->symbol();
  } else if (auto* addr = dynamic_cast<IR_StaticVarAddr*>(&ir)) {
    if (auto* str = dynamic_cast<const StaticString*>(addr->object())) {
      op["op"] = "string";
      op["text"] = str->text;
    } else if (auto* state = dynamic_cast<const StaticBasic*>(addr->object());
               state && state->type_name == "state") {
      op["op"] = "state";
      op["size"] = state->data.size() - state->get_addr_offset();
      for (auto& sym : state->symbols) {
        op["fields"].push_back({sym.offset - state->get_addr_offset(), sym.name});
      }
    } else if (auto* data = dynamic_cast<const StaticStructure*>(addr->object())) {
      op["op"] = "static";
      op["offset"] = data->get_addr_offset();
      op["size"] = data->data.size();
    }
  } else if (auto* literal = dynamic_cast<IR_StaticVarLoad*>(&ir)) {
    if (auto* number = dynamic_cast<const StaticFloat*>(literal->object())) {
      op["op"] = "float";
      op["value"] = number->value;
    }
  } else if (auto* func = dynamic_cast<IR_FunctionAddr*>(&ir)) {
    op["op"] = "function";
    op["name"] = func->function()->name();
  } else if (auto* stack = dynamic_cast<IR_GetStackAddr*>(&ir)) {
    op["op"] = "stack";
    op["slot"] = stack->slot();
  } else if (auto* load = dynamic_cast<IR_LoadConstOffset*>(&ir)) {
    op["op"] = "load";
    op["offset"] = load->offset();
    op["size"] = load->info().size;
    op["signed"] = load->info().sign_extend;
  } else if (auto* store = dynamic_cast<IR_StoreConstOffset*>(&ir)) {
    op["op"] = "store";
    op["offset"] = store->offset();
    op["size"] = store->size();
  } else if (auto* branch = dynamic_cast<IR_ConditionalBranch*>(&ir)) {
    const auto& cond = branch->condition;
    op["op"] = "branch";
    op["target"] = operands.jumps.at(0);
    op["signed"] = cond.is_signed;
    op["float"] = cond.is_float;
    switch (cond.kind) {
      case ConditionKind::EQUAL:
        op["cmp"] = "==";
        break;
      case ConditionKind::NOT_EQUAL:
        op["cmp"] = "!=";
        break;
      case ConditionKind::LT:
        op["cmp"] = "<";
        break;
      case ConditionKind::LEQ:
        op["cmp"] = "<=";
        break;
      case ConditionKind::GT:
        op["cmp"] = ">";
        break;
      case ConditionKind::GEQ:
        op["cmp"] = ">=";
        break;
      default:
        throw std::runtime_error("Invalid GOAL condition");
    }
  } else if (dynamic_cast<IR_GotoLabel*>(&ir)) {
    op["op"] = "goto";
    op["target"] = operands.jumps.at(0);
  } else if (dynamic_cast<IR_RegSet*>(&ir) || dynamic_cast<IR_Return*>(&ir)) {
    const bool returning = dynamic_cast<IR_Return*>(&ir);
    const auto& src = operands.read.at(0);
    const auto& dst = operands.write.at(0);
    // regset_common changes the width on transfers between register classes.
    // Scalar-to-vector MOVSS would need the previous upper lanes on x86.
    if (!(src.reg_class == RegClass::FLOAT && is_packed(dst))) {
      op["op"] = returning ? "return" : "move";
      if (returning && is_packed(dst))
        op["packed"] = true;
      if (src.reg_class == RegClass::FLOAT && dst.reg_class == RegClass::GPR_64) {
        op["sign_extend"] = 32;
      } else if (dst.reg_class == RegClass::FLOAT && src.reg_class != RegClass::FLOAT) {
        op["truncate"] = 32;
      } else if (is_packed(src) != is_packed(dst)) {
        op["truncate"] = 64;
      }
    }
  } else if (dynamic_cast<IR_FunctionCall*>(&ir)) {
    op["op"] = "call";
    if (std::any_of(operands.read.begin(), operands.read.end(), is_packed) ||
        std::any_of(operands.write.begin(), operands.write.end(), is_packed)) {
      op["packed_args"] = json::array();
      for (size_t i = 1; i < operands.read.size(); ++i)
        op["packed_args"].push_back(is_packed(operands.read[i]));
    }
  } else if (dynamic_cast<IR_ValueReset*>(&ir)) {
    op["op"] = "reset";
  } else if (dynamic_cast<IR_Null*>(&ir) || dynamic_cast<IR_Nop*>(&ir)) {
    op["op"] = "nop";
  } else if (auto* math = dynamic_cast<IR_IntegerMath*>(&ir)) {
    switch (math->get_kind()) {
      case IntegerMathKind::ADD_64:
        op["op"] = "add";
        break;
      case IntegerMathKind::SUB_64:
        op["op"] = "sub";
        break;
      case IntegerMathKind::AND_64:
        op["op"] = "and";
        break;
      case IntegerMathKind::OR_64:
        op["op"] = "or";
        break;
      case IntegerMathKind::XOR_64:
        op["op"] = "xor";
        break;
      case IntegerMathKind::NOT_64:
        op["op"] = "not";
        break;
      case IntegerMathKind::IMUL_32:
        op["op"] = "mul32";
        break;
      case IntegerMathKind::IDIV_32:
        op["op"] = "div32";
        break;
      case IntegerMathKind::IMUL_64:
        op["op"] = "mul64";
        break;
      case IntegerMathKind::SHL_64:
      case IntegerMathKind::SHR_64:
      case IntegerMathKind::SAR_64:
        op["op"] = math->get_kind() == IntegerMathKind::SHL_64   ? "shl"
                   : math->get_kind() == IntegerMathKind::SHR_64 ? "shr"
                                                                 : "sar";
        op["amount"] = math->shift_amount();
        break;
      case IntegerMathKind::SHRV_64:
        op["op"] = "shrv";
        break;
      case IntegerMathKind::SHLV_64:
        op["op"] = "shlv";
        break;
      case IntegerMathKind::SARV_64:
        op["op"] = "sarv";
        break;
      default:
        break;
    }
  } else if (auto* vector = dynamic_cast<IR_VFMath3Asm*>(&ir)) {
    if (vector->get_kind() == IR_VFMath3Asm::Kind::XOR && operands.read.size() == 2 &&
        operands.write.size() == 1) {
      op["op"] = "xor128";
    }
  } else if (dynamic_cast<IR_RegSetAsm*>(&ir)) {
    // The uncolored form has no virtual operands. Only export the MOVQ
    // direction used by make-u128, which clears the destination's upper half.
    if (operands.read.size() == 1 && operands.write.size() == 1 &&
        operands.read[0].reg_class == RegClass::GPR_64 &&
        operands.write[0].reg_class == RegClass::INT_128) {
      op["op"] = "move";
      op["truncate"] = 64;
    }
  } else if (auto* packed = dynamic_cast<IR_Int128Math3Asm*>(&ir)) {
    if (operands.read.size() == 2 && operands.write.size() == 1) {
      if (packed->get_kind() == IR_Int128Math3Asm::Kind::PCPYLD) {
        op["op"] = "pcpyld";
      } else if (packed->get_kind() == IR_Int128Math3Asm::Kind::PCPYUD) {
        op["op"] = "pcpyud";
      }
    }
  } else if (auto* math = dynamic_cast<IR_FloatMath*>(&ir)) {
    switch (math->get_kind()) {
      case FloatMathKind::ADD_SS:
        op["op"] = "fadd";
        break;
      case FloatMathKind::SUB_SS:
        op["op"] = "fsub";
        break;
      case FloatMathKind::MUL_SS:
        op["op"] = "fmul";
        break;
      case FloatMathKind::DIV_SS:
        op["op"] = "fdiv";
        break;
      case FloatMathKind::SQRT_SS:
        op["op"] = "fsqrt";
        break;
      default:
        break;
    }
  } else if (dynamic_cast<IR_IntToFloat*>(&ir)) {
    op["op"] = "i2f";
  } else if (dynamic_cast<IR_FloatToInt*>(&ir)) {
    op["op"] = "f2i";
  }
  if (!op.contains("op")) {
    op["op"] = "unsupported";
    op["detail"] = ir.print();
  }
  return op;
}
}  // namespace

int main(int argc, char** argv) {
  if (argc < 4 || !file_util::setup_project_path(fs::current_path(), true)) {
    std::cerr << "Run goal-wasm-ir <repo-relative.gc|--objects> <output.json> <x86|arm64> "
                 "[engine unit names...] from project root\n";
    return 2;
  }
  try {
    const std::string profile = argv[3];
    if (profile != "x86" && profile != "arm64") {
      throw std::runtime_error("Unknown source profile");
    }
    auto isa = profile == "x86" ? emitter::InstructionSet::X86 : emitter::InstructionSet::ARM64;
    const bool objects = std::string(argv[1]) == "--objects";
    if (!objects && argc != 4) {
      throw std::runtime_error("Extra unit names require --objects");
    }
    if (objects && profile != "x86") {
      throw std::runtime_error("Only x86 v3 object bindings are supported");
    }
    Compiler compiler(GameVersion::Jak1, isa);
    json result = {{"profile", profile}, {"functions", json::array()}};
    std::map<std::string, unsigned> gaps;
    unsigned checked = 0;
    // Kernel definitions and macros in KERNEL.CGO dependency order. No object files written.
    std::map<std::string, FileEnv*> units;
    for (auto name : kernel_units) {
      auto source = compiler.get_goos().reader.read_from_file(
          {"goal_src", "jak1", "kernel", std::string(name) + ".gc"});
      auto* unit = compiler.compile_object_file(name, source, true);
      units[name] = unit;
      // Inventory unsupported instruction kinds separately from fixture execution.
      unsigned unsupported = 0;
      for (auto& fn : unit->functions()) {
        const bool initializer = fn->name() == "top-level";
        if (initializer) {
          result["startup_scan"][name]["instructions"] = fn->code().size();
        }
        for (auto& ir : fn->code()) {
          ++checked;
          auto op = instruction(*ir);
          if (op["op"] == "unsupported") {
            auto detail = op["detail"].get<std::string>();
            ++gaps[detail.substr(0, detail.find(' '))];
            if (initializer) {
              if (unsupported == 0) {
                result["startup_scan"][name]["first_unhandled"] = detail;
              }
              ++unsupported;
            }
          }
        }
      }
      result["startup_scan"][name]["unhandled"] = unsupported;
    }
    result["kernel_scan"] = {{"instructions", checked}, {"unhandled", gaps}};
    auto emit = [&](const std::unique_ptr<FunctionEnv>& func, const std::string& prefix,
                    const FunctionDebugInfo* native = nullptr) {
      json record = {{"name", prefix + func->name()},
                     {"params", func->params.size()},
                     {"slots", func->stack_slots_used_for_stack_vars()},
                     {"registers", func->max_vars()},
                     {"bindings", json::object()},
                     {"code", json::array()}};
      for (auto& r : func->reg_vals()) {
        if (auto hw = r->rlet_constraint()) {
          record["bindings"][std::to_string(r->ireg().id)] = hw->print(isa);
        }
      }
      if (native) {
        if (native->ir_strings.size() != func->code().size()) {
          throw std::runtime_error("IR length mismatch in " + func->name());
        }
        record["segment"] = native->seg;
        record["offset"] = native->offset_in_seg;
        record["native"] = native->generated_code;
        // One IR can produce multiple instructions, or no instructions at all.
        for (auto& ins : native->instructions) {
          if (ins.ir_idx >= 0) {
            record["locations"].push_back({native->offset_in_seg + ins.offset, ins.ir_idx});
          }
        }
      }
      for (auto& ir : func->code()) {
        if (native && ir->print() != native->ir_strings.at(record["code"].size())) {
          throw std::runtime_error("IR mismatch in " + func->name());
        }
        auto op = instruction(*ir);
        // The active process exits via an x86 push/ret pair. Keep the two
        // typed operations here so the object backend can verify the pair.
        if (native && prefix == "gkernel/" && func->name() == "(method deactivate process)") {
          if (dynamic_cast<IR_AsmPush*>(ir.get())) {
            op["op"] = "asm-push";
          } else if (dynamic_cast<IR_AsmRet*>(ir.get())) {
            op["op"] = "asm-ret";
          }
        }
        if (op["op"] == "function") {
          op["name"] = prefix + op["name"].get<std::string>();
        }
        record["code"].push_back(op);
      }
      result["functions"].push_back(record);
    };
    if (objects) {
      // Keep the typed IR intact. Run the normal native back end in a separate
      // compiler for its instruction map only, without writing or loading code.
      Compiler layout(GameVersion::Jak1, isa);
      auto emit_unit = [&](const std::string& name, const std::string& path) {
        CompilationOptions options;
        options.filename = path;
        options.color = true;
        layout.asm_file(options);
        auto& info = layout.get_debugger().get_debug_info_for_object(name);
        for (auto& fn : units.at(name)->functions()) {
          emit(fn, name + "/", &info.function_by_name(fn->name()));
        }
      };
      for (std::string name : kernel_units) {
        emit_unit(name, "goal_src/jak1/kernel/" + name + ".gc");
      }
      // The archive order is a runtime constraint. Compile-time dependencies
      // are different: for instance, pc-debug-methods uses game-info and
      // target declarations which are linked much later in GAME.CGO.
      std::set<std::string> requested;
      for (int i = 4; i < argc; ++i) {
        std::string name(argv[i]);
        if (name.empty() || fs::path(name).filename() != name || units.count(name) ||
            !requested.insert(name).second) {
          throw std::runtime_error("Invalid or duplicate engine unit " + name);
        }
      }
      if (!requested.empty()) {
        // GOAL source basenames are unique within a game (as in MakeSystem).
        std::map<std::string, std::string> paths;
        for (const auto& file : fs::recursive_directory_iterator("goal_src/jak1")) {
          const auto& path = file.path();
          if (path.extension() == ".gc" &&
              !paths.emplace(path.stem().string(), path.generic_string()).second) {
            throw std::runtime_error("Ambiguous GOAL source " + path.filename().string());
          }
        }
        // Visit targets in archive order. Pull later declarations forward
        // when game.gp requires them, but never run their initializers here.
        for (int i = 4; i < argc; ++i) {
          const std::string target(argv[i]);
          if (units.count(target)) {
            continue;
          }
          auto deps = compiler.make_system().get_dependencies("out/jak1/obj/" + target + ".o");
          for (const auto& dep : deps) {
            const auto name = fs::path(dep).stem().string();
            if (units.count(name)) {
              continue;
            }
            if (fs::path(dep).extension() != ".o" || !paths.count(name)) {
              throw std::runtime_error("Unsupported GOAL dependency " + dep);
            }
            const auto& path = paths.at(name);
            auto source = compiler.get_goos().reader.read_from_file({path});
            units[name] = compiler.compile_object_file(name, source, true);
            if (requested.count(name)) {
              emit_unit(name, path);
            } else {
              // Definitions only. No bundling, binding, or early execution.
              auto forms = layout.get_goos().reader.read_from_file({path});
              layout.compile_object_file(name, forms, true);
            }
          }
        }
      }
    } else {
      auto* kernel = units.at("gkernel");
      auto forms = compiler.get_goos().reader.read_from_file({argv[1]});
      auto* file = compiler.compile_object_file("probe", forms, true);
      // Include the actual kernel tree search and its anonymous name predicate.
      // Namespace file-local function labels separately from the test object.
      std::set<std::string> selected = {"process-by-name", "search-process-tree"};
      for (auto& fn : kernel->functions()) {
        if (selected.count(fn->name())) {
          for (auto& ir : fn->code()) {
            if (auto* addr = dynamic_cast<IR_FunctionAddr*>(ir.get())) {
              selected.insert(addr->function()->name());
            }
          }
        }
      }
      for (auto& fn : kernel->functions()) {
        if (selected.count(fn->name())) {
          emit(fn, "gkernel/");
        }
      }
      for (auto& fn : file->functions()) {
        emit(fn, "");
      }
    }
    std::ofstream out;
    out.exceptions(std::ios::badbit | std::ios::failbit);
    out.open(argv[2]);
    out << result.dump(2) << '\n';
    out.close();
    return 0;
  } catch (const std::exception& error) {
    std::cerr << error.what() << '\n';
    return 1;
  }
}
