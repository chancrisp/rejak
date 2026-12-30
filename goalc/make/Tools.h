#pragma once

#include <unordered_set>

#include "common/goos/Reader.h"
#include "common/util/DgoWriter.h"

#include "goalc/make/Tool.h"

class Compiler;

class CompilerTool : public Tool {
 public:
  CompilerTool(Compiler* compiler);
  bool run(const ToolInput& task, const PathMap& path_map) override;
  bool needs_run(const ToolInput& task, const PathMap& path_map) override;
  void restore_object(const std::string& source);

 private:
  Compiler* m_compiler = nullptr;
  std::unordered_set<std::string> m_restored;
};

class DgoTool : public Tool {
 public:
  explicit DgoTool(bool cache_objects = false);
  bool run(const ToolInput& task, const PathMap& path_map) override;
  std::vector<std::string> get_additional_dependencies(const ToolInput&,
                                                       const PathMap& path_map) override;

 private:
  goos::Reader m_reader;
  std::unique_ptr<DgoObjectCache> m_cache;
};

class TpageDirTool : public Tool {
 public:
  TpageDirTool();
  bool run(const ToolInput& task, const PathMap& path_map) override;
};

class CopyTool : public Tool {
 public:
  CopyTool();
  bool run(const ToolInput& task, const PathMap& path_map) override;
};

class GameCntTool : public Tool {
 public:
  GameCntTool();
  bool run(const ToolInput& task, const PathMap& path_map) override;
};

class TextTool : public Tool {
 public:
  TextTool();
  bool run(const ToolInput& task, const PathMap& path_map) override;
  bool needs_run(const ToolInput& task, const PathMap& path_map) override;
};

class GroupTool : public Tool {
 public:
  GroupTool();
  bool run(const ToolInput& task, const PathMap& path_map) override;
};

class SubtitleTool : public Tool {
 public:
  SubtitleTool();
  bool run(const ToolInput& task, const PathMap& path_map) override;
  bool needs_run(const ToolInput& task, const PathMap& path_map) override;
};

class SubtitleV2Tool : public Tool {
 public:
  SubtitleV2Tool();
  bool run(const ToolInput& task, const PathMap& path_map) override;
  bool needs_run(const ToolInput& task, const PathMap& path_map) override;
};

class BuildLevelTool : public Tool {
 public:
  BuildLevelTool();
  bool run(const ToolInput& task, const PathMap& path_map) override;
  bool needs_run(const ToolInput& task, const PathMap& path_map) override;
};

class BuildLevel2Tool : public Tool {
 public:
  BuildLevel2Tool();
  bool run(const ToolInput& task, const PathMap& path_map) override;
  bool needs_run(const ToolInput& task, const PathMap& path_map) override;
};

class BuildLevel3Tool : public Tool {
 public:
  BuildLevel3Tool();
  bool run(const ToolInput& task, const PathMap& path_map) override;
  bool needs_run(const ToolInput& task, const PathMap& path_map) override;
};

class BuildActorTool : public Tool {
 public:
  BuildActorTool();
  bool run(const ToolInput& task, const PathMap& path_map) override;
  bool needs_run(const ToolInput& task, const PathMap& path_map) override;

 private:
  goos::Reader m_reader;
};

class BuildActor2Tool : public Tool {
 public:
  BuildActor2Tool();
  bool run(const ToolInput& task, const PathMap& path_map) override;
  bool needs_run(const ToolInput& task, const PathMap& path_map) override;

 private:
  goos::Reader m_reader;
};

class BuildActor3Tool : public Tool {
 public:
  BuildActor3Tool();
  bool run(const ToolInput& task, const PathMap& path_map) override;
  bool needs_run(const ToolInput& task, const PathMap& path_map) override;

 private:
  goos::Reader m_reader;
};
