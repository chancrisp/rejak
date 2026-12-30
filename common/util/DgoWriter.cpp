/*!
 * @file DgoWriter.cpp
 * Create a DGO from existing files.
 */

#include "DgoWriter.h"

#include "BinaryWriter.h"
#include "FileUtil.h"

namespace {
const std::vector<uint8_t>& read_object(const fs::path& path, DgoObjectCache& cache) {
  // A large edit session can touch hundreds of packages. Bound the retained
  // object bytes and use full resolution timestamps for rapid consecutive edits.
  constexpr size_t limit = 32 * 1024 * 1024;
  if (cache.size > limit) {
    cache.objects.clear();
    cache.size = 0;
  }
  const auto modified = std::filesystem::last_write_time(std::filesystem::path(path.native()));
  auto [it, inserted] = cache.objects.try_emplace(path.string());
  auto& entry = it->second;
  if (inserted || entry.modified != modified) {
    auto bytes = file_util::read_binary_file(path);
    cache.size = cache.size - entry.bytes.size() + bytes.size();
    entry = {modified, std::move(bytes)};
  }
  return entry.bytes;
}
}  // namespace

void build_dgo(const DgoDescription& description, const std::string& output_prefix) {
  build_dgo(description, output_prefix, nullptr);
}

void build_dgo(const DgoDescription& description,
               const std::string& output_prefix,
               DgoObjectCache* cache) {
  BinaryWriter writer;
  // dgo header
  writer.add<uint32_t>(description.entries.size());
  writer.add_cstr_len(description.dgo_name.c_str(), 60);

  const auto dir = file_util::get_jak_project_dir() / "out" / output_prefix / "obj";
  for (const auto& obj : description.entries) {
    const auto file_path = dir / obj.file_name;
    // A missing member is an error. Writing fewer members than the count
    // in the header would replace a working archive with an incomplete one.
    std::vector<uint8_t> from_disk;
    if (!cache) {
      from_disk = file_util::read_binary_file(file_path);
    }
    const auto& obj_data = cache ? read_object(file_path, *cache) : from_disk;
    // size
    writer.add<uint32_t>(obj_data.size());
    // name
    writer.add_str_len(obj.name_in_dgo, 60);
    // data
    writer.add_data(obj_data.data(), obj_data.size());
    // pad
    while (writer.get_size() & 0xf) {
      writer.add<uint8_t>(0);
    }
  }

  // Ensure the output directory exists
  const auto dgo_path =
      file_util::get_jak_project_dir() / "out" / output_prefix / "iso" / description.dgo_name;
  file_util::create_dir_if_needed_for_file(dgo_path);
  writer.write_to_file(dgo_path);
}
