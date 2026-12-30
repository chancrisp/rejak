// Offline helper for Build-Atlas.py. Use the same reader as the renderer so
// packed vertex formats and FR3 version checks live in one place.
#include <cstdint>
#include <fstream>
#include <iterator>
#include "common/custom_data/Tfrag3Data.h"
#include "common/util/compress.h"

int main(int argc, char** argv) {
  if (argc != 3) return 1;
  std::ifstream source(argv[1], std::ios::binary);
  std::vector<char> packed((std::istreambuf_iterator<char>(source)), {});
  if (packed.size() < 16) return 2;
  auto bytes = compression::decompress_zstd(packed.data(), packed.size());
  Serializer ser(bytes.data(), bytes.size());
  tfrag3::Level level;
  level.serialize(ser);
  auto& vertices = level.collision.vertices;
  if (vertices.size() % 3 || vertices.empty()) return 3;
  std::ofstream sink(argv[2], std::ios::binary);
  for (const auto& vertex : vertices) {
    float xyz[]{vertex.x / 4096.f, vertex.y / 4096.f, vertex.z / 4096.f};
    sink.write(reinterpret_cast<const char*>(xyz), sizeof(xyz));
  }
  return sink.flush() ? 0 : 4;
}
