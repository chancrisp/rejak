#pragma once

/*!
 * @file DgoWriter.h
 * Create a DGO from existing files.
 */

#include <cstdint>
#include <filesystem>
#include <string>
#include <unordered_map>
#include <vector>

struct DgoDescription {
  std::string dgo_name;
  struct DgoEntry {
    std::string file_name;
    std::string name_in_dgo;
  };
  std::vector<DgoEntry> entries;
};

// Optional, owned by one build session. Standard builds always read from disk.
struct DgoObjectCache {
  struct Entry {
    std::filesystem::file_time_type modified;
    std::vector<uint8_t> bytes;
  };
  std::unordered_map<std::string, Entry> objects;
  size_t size = 0;
};

void build_dgo(const DgoDescription& description, const std::string& output_prefix);
void build_dgo(const DgoDescription& description,
               const std::string& output_prefix,
               DgoObjectCache* cache);
