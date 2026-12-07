using System;
using System.IO;
using Lumina.Data.Files;
using Oathbound.Plugin.Config;
using Oathbound.Plugin.UI;
using Xunit;

namespace Oathbound.Plugin.Tests;

/// Requirement "3D leash follows the rope and the look": one set of files per look.
public class LeashModelFilesTests
{
    private static readonly LeashLook Gold = LeashLook.Default with { Metal = "gold" };

    [Fact]
    public void The_same_look_gives_the_same_folder()
    {
        Assert.Equal(LeashModelFiles.Hash(LeashStyle.Chain, LeashLook.Default), LeashModelFiles.Hash(LeashStyle.Chain, LeashLook.Default));
        Assert.Equal(LeashModelFiles.Hash(LeashStyle.Chain, LeashLook.Default),
            LeashModelFiles.Hash(LeashStyle.Chain, LeashLook.Default with { Type = LeashType.Nipples }));
    }

    [Fact]
    public void A_different_metal_handle_or_style_gives_a_different_folder()
    {
        var plain = LeashModelFiles.Hash(LeashStyle.Chain, LeashLook.Default);
        Assert.NotEqual(plain, LeashModelFiles.Hash(LeashStyle.Chain, Gold));
        Assert.NotEqual(plain, LeashModelFiles.Hash(LeashStyle.Chain, LeashLook.Default with { Handle = "red" }));
        Assert.NotEqual(plain, LeashModelFiles.Hash(LeashStyle.Line, LeashLook.Default));
    }

    [Fact]
    public void Writes_every_game_file_once_and_clears_old_folders_on_load()
    {
        var root = Path.Combine(Path.GetTempPath(), "oathbound-leash-" + Guid.NewGuid().ToString("N"));
        try
        {
            var files = new LeashModelFiles(root);
            var map = files.Ensure(LeashStyle.Chain, Gold);
            Assert.Equal(6, map.Count);
            Assert.All(map.Values, path => Assert.True(File.Exists(path)));
            Assert.Same(map, files.Ensure(LeashStyle.Chain, Gold));
            LuminaParse.Load<MdlFile>(File.ReadAllBytes(map[LeashModelRig.ModelPath]));

            _ = new LeashModelFiles(root);
            Assert.False(Directory.Exists(files.Folder(LeashStyle.Chain, Gold)));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
