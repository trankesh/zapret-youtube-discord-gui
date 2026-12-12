using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace ZapretDesktop
{
    public sealed partial class Shell
    {
        UIElement YoutubeSettings()
        {
            string root=Root;
            var mode=new ComboBox {
                ItemsSource=new[]{"Выключен","WS Fake","WS Disorder · по умолчанию","WS Disorder 2"},
                SelectedIndex=Array.IndexOf(Flowseal2.YoutubeModes,Flowseal2.YoutubeMode(root))
            };
            var notice=Text("Помогает с загрузкой видео YouTube. Скорость может снизиться. При включённом режиме проверяй воспроизведение в браузере.",14,Muted);
            return Card(Stack(Label("YOUTUBE WS"),notice,new Border {Height=10},mode,new Border {Height=10},
                Wide("Сохранить режим",()=>{
                    NeedBundle(); EnsureStopped();
                    Flowseal2.SaveYoutubeMode(root,Flowseal2.YoutubeModes[mode.SelectedIndex]);
                    notice.Text="Режим сохранён. Запусти стратегию заново. Если пользуешься службой, переустанови её.";
                },true)));
        }

        UIElement ActiveFakesSettings()
        {
            string root=Root;
            var files=Directory.GetFiles(Path.Combine(root,"bin"),"*.bin")
                .Select(Path.GetFileName).Where(name=>!name.StartsWith("ACTIVE_",StringComparison.OrdinalIgnoreCase)).OrderBy(name=>name).ToArray();
            var content=Stack(Label("ОБЩИЕ ПАКЕТЫ FLOWSEAL"));
            foreach (var item in new[]{Tuple.Create("Discord UDP","ACTIVE_DISCORD_UDP.bin"),Tuple.Create("Game UDP","ACTIVE_GAME_UDP.bin")}) {
                var name=Text(item.Item1,15,null);
                var status=Text("",14,Muted);
                var source=new ComboBox { ItemsSource=files };
                Action refresh=()=>{
                    string current=StrategyFakes.CurrentActive(root,item.Item2,files);
                    source.SelectedItem=current;
                    status.Text=current==null ? "Текущий пакет не совпадает с вариантами из папки bin." : "Текущий пакет · "+current;
                };
                refresh();
                content.Children.Add(name); content.Children.Add(status); Gap(content,8); content.Children.Add(source); Gap(content,8);
                content.Children.Add(Wide("Заменить "+item.Item1,()=>{
                    NeedBundle(); EnsureStopped();
                    if (source.SelectedItem==null) throw new InvalidOperationException("Выбери .bin-файл.");
                    StrategyFakes.SetActive(root,item.Item2,(string)source.SelectedItem);
                    refresh(); status.Text+=". Предыдущий файл сохранён в .ui-backup.";
                }));
            }
            return Card(content);
        }
    }
}
