using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Localization.Fonts;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace TerraSpire;

[HarmonyPatch(typeof(NEventRoom),"SetOptions")]
internal static class WorkshopPage
{
    private static void Postfix(NEventRoom __instance,MegaCrit.Sts2.Core.Models.EventModel eventModel)
    {
        if(eventModel is not GoblinWorkshop workshop)return;
        if(__instance.GetNodeOrNull<Control>("TerraAnvil") is {} previous)
        {__instance.RemoveChild(previous);previous.QueueFree();}
        bool active=workshop.AtAnvil&&!workshop.IsFinished;
        if(__instance.Layout is {} layout)layout.Visible=!active;
        if(!active)return;
        var root=new Control{Name="TerraAnvil",MouseFilter=Control.MouseFilterEnum.Stop};
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        __instance.AddChild(root);
        Control backdrop=File.Exists(Path.Combine(Entry.Directory,"assets","goblin_anvil_backdrop.png"))
            ?new TextureRect
            {
                Name="TerraAnvilBackdrop",Texture=HdArt.Texture("goblin_anvil_backdrop.png"),
                ExpandMode=TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode=TextureRect.StretchModeEnum.KeepAspectCovered,
                TextureFilter=CanvasItem.TextureFilterEnum.LinearWithMipmaps,
                MouseFilter=Control.MouseFilterEnum.Ignore
            }
            :new ColorRect{Name="TerraAnvilBackdrop",Color=new Color("#101b22"),MouseFilter=Control.MouseFilterEnum.Ignore};
        backdrop.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);root.AddChild(backdrop);
        var panel=new Control{Position=new(260,180),Size=new(1400,760),MouseFilter=Control.MouseFilterEnum.Ignore};
        root.AddChild(panel);
        AddLabel(panel,TLoc.Localize("哥布林铁砧"),new(700,15),new(620,65),42,new("#dfbf72"));
        AddLabel(panel,TLoc.Format($"金币  {workshop.Owner!.Gold}"),new(700,95),new(620,50),28,new("#dfbf72"));
        var card=workshop.SelectedCard!;
        var preview=NCard.Create(card);
        if(preview!=null)
        {
            panel.AddChild(preview);preview.Position=new(300,365);preview.Scale=Vector2.One*1.2f;
            preview.MouseFilter=Control.MouseFilterEnum.Ignore;
            preview.UpdateVisuals(PileType.None,CardPreviewMode.Normal);
        }
        string enchantment=card.Enchantment?.Title.GetFormattedText()??TLoc.Localize("无附魔");
        AddLabel(panel,enchantment,new(700,175),new(620,50),32,Colors.White);
        AddLabel(panel,workshop.LastResult,new(700,235),new(620,50),24,new("#9dc0b7"));
        AddLabel(panel,TLoc.Localize("重铸抵扣75% · 祛魔返还60%"),new(700,290),new(620,40),22,new("#a5afb3"));
        var options=new VBoxContainer{Position=new(680,370),Size=new(660,300)};
        options.AddThemeConstantOverride("separation",18);panel.AddChild(options);
        var created=new List<NEventOptionButton>();
        for(int i=0;i<workshop.CurrentOptions.Count;i++)
        {
            var button=NEventOptionButton.Create(workshop,workshop.CurrentOptions[i],i);
            button.CustomMinimumSize=new(660,88);
            options.AddChild(button);button.EnableButton();
            created.Add(button);
        }
        for(int i=0;i<created.Count;i++)
        {
            if(i>0)created[i].FocusNeighborTop=created[i-1].GetPath();
            if(i+1<created.Count)created[i].FocusNeighborBottom=created[i+1].GetPath();
        }
        created.FirstOrDefault(b=>!b.Option.IsLocked)?.GrabFocus();
    }

    [HarmonyPatch(typeof(NEventRoom),"OptionButtonClicked")]
    private static class WorkshopButtonLockPatch
    {
        private static void Prefix(NEventRoom __instance,MegaCrit.Sts2.Core.Events.EventOption? option)
        {
            if(option==null||option.IsLocked)return;
            if(__instance.GetNodeOrNull<Control>("TerraAnvil") is not {} anvil)return;
            foreach(var btn in anvil.FindChildren("*","Control",true,false).OfType<NEventOptionButton>())
                btn.Disable();
        }
    }
    private static void AddLabel(Control parent,string text,Vector2 position,Vector2 size,int font,Color color)
    {
        var label=new Label{Text=text,Position=position,Size=size,Modulate=color,
            AutowrapMode=TextServer.AutowrapMode.WordSmart,MouseFilter=Control.MouseFilterEnum.Ignore};
        label.ApplyLocaleFontSubstitution(FontType.Regular,"font");
        label.AddThemeFontSizeOverride("font_size",font);parent.AddChild(label);
    }
}
