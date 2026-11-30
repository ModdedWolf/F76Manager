using F76ManagerApp.Managers.Esp;

string vanilla = @"D:\Users\modded\Desktop\Source Code\1.Fallout\F76Manager-Source\Release\Backups\Vanilla\Steam\SeventySix - Shaders.ba2";
string mod = @"D:\Users\modded\Downloads\VisableStealths.ba2";
string[] outs = {
  @"D:\Users\modded\Desktop\Source Code\1.Fallout\F76Manager-Source\Release\Bundles\ESP_StealthOutline5.ba2",
  @"D:\Users\modded\Desktop\Source Code\1.Fallout\F76Manager-Source\Release\Bundles\ESP_StealthOutline4.ba2",
};
foreach (var outPath in outs)
{
  if (!File.Exists(outPath) && !outPath.Contains("Outline5")) continue;
  Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
  var r = StealthShaderPatcher.Build(vanilla, mod, 1f, 0f, 1f, 4f, outPath);
  Console.WriteLine($"{Path.GetFileName(outPath)} ok={r.Ok} err={r.Error}");
}
string liveSrc = outs.First(File.Exists);
string live = @"D:\Steam\steamapps\common\Fallout76\Data\SeventySix - Shaders.ba2";
File.Copy(liveSrc, live, true);
Console.WriteLine($"applied {Path.GetFileName(liveSrc)}");

var body = StealthShaderPatcher.ParseGroups(StealthShaderPatcher.ReadShaderFxp(live))
  .Where(g => g.Name == StealthShaderPatcher.RefractionGroup).Select(g => {
    var fxp = StealthShaderPatcher.ReadShaderFxp(live);
    return fxp.AsSpan(g.BodyOffset, g.BodySize).ToArray();
  }).First();
StealthShaderPatcher.TryFindOutlineColor(body, out var hit, out var err);
Console.WriteLine($"color=({hit.R},{hit.G},{hit.B}) opcode check verify={StealthShaderPatcher.TryVerifyCloakOnlyPatch(body, out var ve)} {ve}");
