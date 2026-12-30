
#include "Tool.h"

#include <algorithm>
#include <filesystem>
#include <string_view>

#include "common/util/FileUtil.h"

#include "goalc/make/BuildFileTimes.h"

#include "fmt/format.h"

namespace disk = std::filesystem;

BuildFileTimes::BuildFileTimes(const PathMap& paths, size_t targets)
    : m_root(file_util::get_jak_project_dir().native()) {
  m_times.reserve(2 * targets);
#ifdef _WIN32
  // The private builder uses a junction for sources and real output folders.
  // Resolve it once per pass instead of traversing it for every GOAL file.
  if (targets >= 32) {
    std::error_code ec;
    m_source_root = disk::canonical(m_root / "goal_src", ec);
    if (ec) {
      m_source_root.clear();
    }
  }
  // Windows directory entries already carry full precision timestamps. Large
  // builds visit nearly every member of these directories, many repeatedly.
  // For small targets, individual lookups are cheaper than enumerating them.
  if (targets >= 256) {
    for (const auto* pattern : {"$OUT/obj/", "$OUT/iso/", "$DECOMP/raw_obj/"}) {
      // An individual GAME package uses few members of the raw art directory.
      if (targets < 512 && std::string_view(pattern) == "$DECOMP/raw_obj/") {
        continue;
      }
      const auto prefix = paths.apply_remaps(pattern);
      if (prefix == pattern) {
        continue;
      }
      std::error_code ec;
      disk::directory_iterator it(m_root / fs::path(prefix).native(), ec);
      for (; !ec && it != disk::directory_iterator{}; it.increment(ec)) {
        std::error_code error;
        if (it->is_symlink(error) || error || !it->is_regular_file(error)) {
          continue;
        }
        const auto stamp = it->last_write_time(error);
        if (!error) {
          m_times.emplace(prefix + fs::path(it->path().filename().native()).string(), stamp);
        }
      }
    }
  }
#else
  (void)paths;
#endif
}

disk::file_time_type BuildFileTimes::modified(const std::string& name) {
  if (auto it = m_times.find(name); it != m_times.end()) {
    return it->second;
  }
  // ghc::filesystem truncates timestamps to whole seconds, missing rapid saves.
#ifdef _WIN32
  constexpr std::string_view prefix = "goal_src/";
  const auto path = !m_source_root.empty() && name.starts_with(prefix)
                        ? m_source_root / fs::path(name.substr(prefix.size())).native()
                        : m_root / fs::path(name).native();
#else
  const auto path = m_root / fs::path(name).native();
#endif
  std::error_code ec;
  const auto time = disk::last_write_time(path, ec);
  if (ec && ec != std::errc::no_such_file_or_directory) {
    throw disk::filesystem_error("Cannot read build timestamp", path, ec);
  }
  m_times.emplace(name, time);
  return time;
}

Tool::Tool(const std::string& name) : m_name(name) {}

bool Tool::needs_run(const ToolInput& task, const PathMap& path_map) {
  if (task.input.empty()) {
    return false;
  }

  std::optional<BuildFileTimes> local;
  auto& times = task.times ? *task.times : local.emplace(path_map, 0);
  const auto modified = [&times](const std::string& name) { return times.modified(name); };
  constexpr auto missing = disk::file_time_type::min();
  auto newest = missing;
  for (const auto& in : task.input) {
    const auto stamp = modified(in);
    if (stamp == missing) {
      throw std::runtime_error(fmt::format("Input file {} does not exist.", in));
    }
    newest = std::max(newest, stamp);
  }
  const auto missing_dep = [&](const auto& deps) {
    for (const auto& dep : deps) {
      const auto stamp = modified(dep);
      if (stamp == missing) {
        return true;
      }
      newest = std::max(newest, stamp);
    }
    return false;
  };
  if (missing_dep(task.deps) || missing_dep(get_additional_dependencies(task, path_map))) {
    return true;
  }
  for (const auto& out : task.output) {
    if (modified(out) < newest) {
      return true;
    }
  }
  return false;
}

std::string PathMap::apply_remaps(const std::string& input) const {
  if (!input.empty() && input[0] == '$') {
    std::string prefix = "$";
    size_t i = 1;
    for (; i < input.size(); i++) {
      char c = input[i];
      if (c == '/') {
        break;
      } else {
        prefix.push_back(c);
      }
    }
    const auto& it = path_remap.find(prefix);
    if (it == path_remap.end()) {
      return input;
    } else {
      std::string result = it->second;
      while (!result.empty() && result.back() == '/') {
        result.pop_back();
      }
      result.insert(result.end(), input.begin() + i, input.end());
      return result;
    }
  } else {
    return input;
  }
}
