#pragma once

#include <filesystem>
#include <string>
#include <unordered_map>

struct PathMap;

// All dependency filtering happens before any tool writes its outputs. Keep
// this snapshot local to that pass so a second build always sees fresh files.
class BuildFileTimes {
 public:
  BuildFileTimes(const PathMap& paths, size_t targets);
  std::filesystem::file_time_type modified(const std::string& name);

 private:
  std::filesystem::path m_root;
#ifdef _WIN32
  std::filesystem::path m_source_root;
#endif
  std::unordered_map<std::string, std::filesystem::file_time_type> m_times;
};
