using System;
using System.IO;
using ReHand.Core;
using ReHand.Tracking;
using UnityEditor;
using UnityEngine;

namespace ReHand.EditorTools
{
    /// <summary>Menus to open the folders where the game saves its files on this laptop.</summary>
    public static class ReHandReportsMenu
    {
        [MenuItem("ReHand/Open Reports Folder", priority = 60)]
        static void OpenReports() => OpenFolder(SessionReport.FolderPath);

        [MenuItem("ReHand/Open Angle Tests Folder", priority = 61)]
        static void OpenAngleTests() => OpenFolder(AngleTestTool.FolderPath);

        [MenuItem("ReHand/Open Saved Data Folder (profile)", priority = 62)]
        static void OpenData() => OpenFolder(Application.persistentDataPath);

        static void OpenFolder(string path)
        {
            Directory.CreateDirectory(path);
            Application.OpenURL(new Uri(path).AbsoluteUri);
            Debug.Log("[ReHand] " + path);
        }
    }
}
