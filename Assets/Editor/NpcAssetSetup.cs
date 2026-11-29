// ============================================================================
// NpcAssetSetup.cs
// NPC 스프라이트 준비 에디터 툴
// - 소스 폴더의 ready_*.png / walk_*.png를 Resources/Sprites/NPC/<캐릭터명>로 복사
// - 플레이어와 동일한 스프라이트 임포트 설정(단일 스프라이트, Point 필터, PPU 100) 적용
// Tools > NPC Asset Setup > Run 으로 실행
// ============================================================================

using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace GameOfDestiny.Editor
{
    /// <summary>
    /// NPC 스프라이트를 Resources 폴더로 복사하고 임포트 설정을 적용하는 에디터 툴
    /// </summary>
    public static class NpcAssetSetup
    {
        // ========================================================================
        // 설정
        // ========================================================================

        // 원본 스프라이트 폴더 (Skeleton Warrior 세트)
        private const string SourceFolder = "Assets/px/sprites/Skeleton Warrior/skeleton commander/commander_royal";

        // 복사 대상 Resources 폴더
        private const string ResourcesRoot = "Assets/Resources/Sprites/NPC";

        // 캐릭터 이름별 폴더
        private const string CharacterName = "CommanderRoyal";

        // 복사할 애니메이션 이름 목록 (파일명 접두사)
        private static readonly string[] AnimationPrefixes = { "ready", "walk" };

        // ========================================================================
        // 메뉴 항목
        // ========================================================================

        /// <summary>
        /// 메뉴를 열면 실행 가능한 항목을 표시한다.
        /// </summary>
        [MenuItem("Tools/NPC Asset Setup/Run", false, 100)]
        public static void RunSetup()
        {
            string targetFolder = $"{ResourcesRoot}/{CharacterName}";

            EnsureFolder(ResourcesRoot);
            EnsureFolder(targetFolder);

            int copied = CopySprites(targetFolder);
            int configured = ApplyImportSettings(targetFolder);

            AssetDatabase.Refresh();

            Debug.Log($"[NpcAssetSetup] 완료 — 복사: {copied}개, 임포트 설정: {configured}개 → {targetFolder}");
        }

        /// <summary>
        /// 현재 설정을 확인하는 로그를 출력한다.
        /// </summary>
        [MenuItem("Tools/NPC Asset Setup/Status", false, 101)]
        public static void PrintStatus()
        {
            string targetFolder = $"{ResourcesRoot}/{CharacterName}";

            if (!AssetDatabase.IsValidFolder(targetFolder))
            {
                Debug.Log($"[NpcAssetSetup] 대상 폴더가 아직 없습니다: {targetFolder}");
                return;
            }

            string[] guids = AssetDatabase.FindAssets("t:Texture", new[] { targetFolder });
            Debug.Log($"[NpcAssetSetup] {targetFolder} 에 텍스처 {guids.Length}개가 있습니다.");

            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                if (importer == null) continue;

                Debug.Log($"[NpcAssetSetup] {Path.GetFileName(path)} — " +
                          $"type={importer.textureType}, " +
                          $"filter={importer.filterMode}, mip={importer.mipmapEnabled}, " +
                          $"ppu={importer.spritePixelsPerUnit}");
            }
        }

        // ========================================================================
        // 복사
        // ========================================================================

        /// <summary>
        /// 소스 폴더에서 애니메이션 프레임 PNG를 대상 폴더로 복사한다.
        /// </summary>
        private static int CopySprites(string targetFolder)
        {
            if (!AssetDatabase.IsValidFolder(SourceFolder))
            {
                Debug.LogError($"[NpcAssetSetup] 소스 폴더를 찾을 수 없습니다: {SourceFolder}");
                return 0;
            }

            int copied = 0;

            foreach (string prefix in AnimationPrefixes)
            {
                string[] guids = AssetDatabase.FindAssets("t:Texture", new[] { SourceFolder });
                List<string> sourcePaths = new List<string>();

                // 접두사가 일치하고 "_숫자" 형태인 텍스처만 수집한다.
                foreach (string guid in guids)
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    string fileName = Path.GetFileNameWithoutExtension(path);

                    if (!fileName.StartsWith(prefix + "_")) continue;
                    if (!int.TryParse(fileName.Substring(prefix.Length + 1), out _)) continue;

                    sourcePaths.Add(path);
                }

                // 프레임 번호 순으로 정렬해 복사 순서를 안정적으로 유지한다.
                sourcePaths.Sort((a, b) =>
                {
                    int numA = ParseFrameNumber(Path.GetFileNameWithoutExtension(a));
                    int numB = ParseFrameNumber(Path.GetFileNameWithoutExtension(b));
                    return numA.CompareTo(numB);
                });

                foreach (string sourcePath in sourcePaths)
                {
                    string fileName = Path.GetFileName(sourcePath);
                    string destPath = $"{targetFolder}/{fileName}";

                    // 이미 존재하면 건너뛴다(재실행 시 GUID 유지).
                    if (AssetDatabase.LoadAssetAtPath<Sprite>(destPath) != null) continue;

                    if (!AssetDatabase.CopyAsset(sourcePath, destPath))
                    {
                        Debug.LogError($"[NpcAssetSetup] 복사 실패: {sourcePath} → {destPath}");
                        continue;
                    }

                    copied++;
                }
            }

            return copied;
        }

        /// <summary>
        /// 파일명에서 프레임 번호를 추출한다. (예: ready_3 → 3)
        /// </summary>
        private static int ParseFrameNumber(string fileNameWithoutExtension)
        {
            int index = fileNameWithoutExtension.LastIndexOf('_');
            if (index < 0) return 0;

            return int.TryParse(fileNameWithoutExtension.Substring(index + 1), out int number) ? number : 0;
        }

        // ========================================================================
        // 임포트 설정
        // ========================================================================

        /// <summary>
        /// 대상 폴더의 모든 텍스처에 스프라이트 임포트 설정을 적용한다.
        /// 플레이어 스프라이트와 동일한 설정(단일 스프라이트, Point 필터, PPU 100).
        /// </summary>
        private static int ApplyImportSettings(string targetFolder)
        {
            string[] guids = AssetDatabase.FindAssets("t:Texture", new[] { targetFolder });
            int count = 0;

            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                if (importer == null) continue;

                // 텍스처를 스프라이트로 취급 (단일 스프라이트)
                // Unity 6에서는 spriteMode/spriteImportMode이 public이 아니므로 Reflection으로 설정한다.
                importer.textureType = TextureImporterType.Sprite;
                SetIntProperty(importer, "spriteImportMode", 1); // Single
                SetIntProperty(importer, "spriteMode", 1); // Single (구버전 호환)

                // 픽셀 아트가 선명하게 보이도록 Point 필터 + 밉맵 비활성화
                importer.filterMode = FilterMode.Point;
                importer.mipmapEnabled = false;
                importer.anisoLevel = 1;

                // 알파 채널 처리
                importer.alphaIsTransparency = true;
                importer.alphaSource = TextureImporterAlphaSource.FromInput;

                // 스프라이트 크기/피벗
                importer.spritePixelsPerUnit = 100f;
                importer.spritePivot = new Vector2(0.5f, 0.5f);
                SetIntProperty(importer, "spriteExtrude", 1);
                SetIntProperty(importer, "spriteMeshType", (int)SpriteMeshType.FullRect);
                SetBoolProperty(importer, "spriteGenerateFallbackPhysicsShape", true);

                // 색 공간 및 텍스처 포맷
                importer.sRGBTexture = true;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.crunchedCompression = false;
                importer.maxTextureSize = 2048;
                importer.npotScale = TextureImporterNPOTScale.None;

                importer.SaveAndReimport();
                count++;
            }

            return count;
        }

        // ========================================================================
        // 유틸리티
        // ========================================================================

        /// <summary>
        /// TextureImporter의 int 타입 프로퍼티를 Reflection으로 설정한다.
        /// Unity 6에서 public으로 노출되지 않은 spriteMode 등의 속성 처리용.
        /// </summary>
        private static void SetIntProperty(TextureImporter importer, string propertyName, int value)
        {
            var property = importer.GetType().GetProperty(propertyName);
            if (property != null && property.CanWrite)
            {
                property.SetValue(importer, value);
            }
        }

        /// <summary>
        /// TextureImporter의 bool 타입 프로퍼티를 Reflection으로 설정한다.
        /// </summary>
        private static void SetBoolProperty(TextureImporter importer, string propertyName, bool value)
        {
            var property = importer.GetType().GetProperty(propertyName);
            if (property != null && property.CanWrite)
            {
                property.SetValue(importer, value);
            }
        }

        /// <summary>
        /// Assets 하위 경로에 폴더를 생성한다(중간 폴더 포함).
        /// </summary>
        private static void EnsureFolder(string folderPath)
        {
            if (AssetDatabase.IsValidFolder(folderPath)) return;

            string[] parts = folderPath.Split('/');
            string current = parts[0]; // "Assets"

            for (int i = 1; i < parts.Length; i++)
            {
                string next = $"{current}/{parts[i]}";

                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[i]);
                }

                current = next;
            }
        }
    }
}
