using CodeWalker.GameFiles;
namespace InternalWareFivemTool {
  // Rebuilds an AWC container with new PCM data in place of the first stream.
  // Keeps the original stream/format metadata so the game audio engine still accepts it.
  public static class AwcBuilder {
    public static byte[] Rebuild(AwcFile original, byte[] wavPcm) {
      var stream = original.AudioStreams[0];
      stream.ReplaceWav(wavPcm); // see README: wire this to your CodeWalker version's AWC write API
      return original.Save();
    }
  }
}
