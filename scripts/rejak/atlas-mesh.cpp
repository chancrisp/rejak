// Offline helper for Build-Atlas.py and the Windows launcher. Use the same reader as the renderer so
// packed vertex formats and FR3 version checks live in one place.
#include <cstdint>
#include <fstream>
#include <iostream>
#include <iterator>
#include <set>
#include <string_view>
#include <vector>
#ifdef _WIN32
#include <fcntl.h>
#include <io.h>
#endif
#include "common/custom_data/Tfrag3Data.h"
#include "common/util/compress.h"

// A length-prefixed UTF-8 name, width, height and RGBA8 pixels. A zero name
// length ends the stream. The game may have other textures with the same name.
static void menu_textures(const tfrag3::Level& level) {
  const std::set<std::string_view> pages = {"gamefontnew", "gamefont", "common", "Hud", "effects",
                                            "progress-minimap", "level-default-shrub",
                                            "level-default-minimap"};
  auto number = [](uint32_t v) { std::cout.write(reinterpret_cast<const char*>(&v), sizeof(v)); };
  for (const auto& tex : level.textures) {
    if (tex.debug_name.empty() || !pages.count(tex.debug_tpage_name) ||
        tex.data.size() != size_t(tex.w) * tex.h) {
      continue;
    }
    number(static_cast<uint32_t>(tex.debug_name.size()));
    std::cout.write(tex.debug_name.data(), tex.debug_name.size());
    number(tex.w);
    number(tex.h);
    std::cout.write(reinterpret_cast<const char*>(tex.data.data()), tex.data.size() * sizeof(u32));
  }
  number(0);
}

int main(int argc, char** argv) {
  if (argc == 2 && std::string_view(argv[1]) == "--help") {
    std::cout << "rejak-atlas <file.fr3> <mesh.tri|--triangles|--menu>\n";
    return 0;
  }
  if (argc != 3) return 1;
  std::ios::sync_with_stdio(false);
  const std::string_view mode(argv[2]);
  const bool pipe = mode == "--triangles" || mode == "--menu";
#ifdef _WIN32
  if (pipe) _setmode(_fileno(stdout), _O_BINARY);
#endif
  std::ifstream source(argv[1], std::ios::binary);
  std::vector<char> packed((std::istreambuf_iterator<char>(source)), {});
  if (packed.size() < 16) return 2;
  auto bytes = compression::decompress_zstd(packed.data(), packed.size());
  Serializer ser(bytes.data(), bytes.size());
  tfrag3::Level level;
  level.serialize(ser);
  if (mode == "--menu") {
    menu_textures(level);
    return std::cout.flush() ? 0 : 4;
  }
  auto& vertices = level.collision.vertices;
  if (vertices.size() % 3 || vertices.empty()) return 3;
  std::ofstream output;
  if (!pipe) output.open(argv[2], std::ios::binary);
  std::ostream& sink = pipe ? std::cout : output;
  for (const auto& vertex : vertices) {
    float xyz[]{vertex.x / 4096.f, vertex.y / 4096.f, vertex.z / 4096.f};
    sink.write(reinterpret_cast<const char*>(xyz), sizeof(xyz));
  }
  return sink.flush() ? 0 : 4;
}
