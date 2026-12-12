using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ZapretDesktop
{
    public sealed partial class Shell
    {
        sealed class SweepSite
        {
            public TextBlock State;
            public Border Background;
            public int Status;
        }
        readonly Dictionary<Target,SweepSite> sweepSites=new Dictionary<Target,SweepSite>();
        TextBlock sweepRound, sweepName, sweepSiteCount;
        StackPanel sweepSiteList;
        ScrollViewer sweepSiteScroll;
        int sweepGeneration, sweepActive, sweepDone;

        StackPanel BuildSweepBoard()
        {
            sweepRound=Label("АВТОПОДБОР");
            sweepName=Text("Подготовка",23,null);
            sweepName.FontWeight=FontWeights.SemiBold;
            sweepOverlayProgress=Text("Загружаем цели проверки…",14,Muted);
            sweepMeter=new WaveIndicator { IsIndeterminate=true, Margin=new Thickness(0,12,0,0) };
            sweepSiteCount=Text("",14,Accent);
            sweepSiteList=new StackPanel();
            sweepSiteScroll=(ScrollViewer)Scroll(sweepSiteList);
            sweepSiteScroll.MaxHeight=226;
            var strategy=Stack(sweepRound,sweepName,new Border {Height=6},sweepOverlayProgress,sweepMeter);
            var strategyCard=new Border { Background=(Brush)Window.Resources["TonalBrush"], CornerRadius=new CornerRadius(10), Padding=new Thickness(14), Child=strategy };
            return Stack(Text("Подбор стратегии",24,null),new Border {Height=14},strategyCard,new Border {Height=14},
                Label("САЙТЫ И АДРЕСА"),sweepSiteCount,new Border {Height=6},sweepSiteScroll);
        }

        static void FadeIn(UIElement element)
        {
            if (SystemParameters.ClientAreaAnimation)
                element.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(0.35,1,TimeSpan.FromMilliseconds(175)));
        }

        int PrepareSweepPass(string name,List<Target> targets,bool baseline)
        {
            ++sweepGeneration;
            sweepActive=0; sweepDone=0;
            sweepRound.Text=baseline ? "ИСХОДНОЕ ПОДКЛЮЧЕНИЕ" : "СТРАТЕГИЯ "+sweepStep+" ИЗ "+(sweepTotal-1);
            sweepName.Text=name;
            sweepOverlayProgress.Text=baseline ? "Проверяем без обхода" : "Запускаем движок…";
            FadeIn(sweepName);
            sweepSites.Clear(); sweepSiteList.Children.Clear(); sweepSiteScroll.ScrollToTop();
            foreach (var target in targets) {
                string address=target.Address.StartsWith("PING:",StringComparison.Ordinal) ? target.Address.Substring(5) : new Uri(target.Address).DnsSafeHost;
                var nameText=Text(FriendlyTarget(target.Name),14,null);
                nameText.TextWrapping=TextWrapping.NoWrap; nameText.TextTrimming=TextTrimming.CharacterEllipsis;
                var domain=Text(address,13,Muted); domain.TextTrimming=TextTrimming.CharacterEllipsis; domain.TextWrapping=TextWrapping.NoWrap;
                var status=Text("В очереди",13,Muted);
                status.VerticalAlignment=VerticalAlignment.Center;
                status.Margin=new Thickness(8,0,0,0);
                var row=new DockPanel();
                DockPanel.SetDock(status,Dock.Right);
                row.Children.Add(status); row.Children.Add(Stack(nameText,domain));
                var item=new Border { Background=(Brush)Window.Resources["ContainerBrush"], CornerRadius=new CornerRadius(8),
                    Child=row, ToolTip=address, Padding=new Thickness(9,6,9,6), Margin=new Thickness(0,0,0,5) };
                sweepSites.Add(target,new SweepSite { State=status, Background=item });
                sweepSiteList.Children.Add(item);
            }
            RefreshSweepSiteCount();
            FadeIn(sweepSiteList);
            BeginTest(name,targets.Count);
            return sweepGeneration;
        }

        Task<TestResult> RunSweepPass(string name,List<Target> targets,int generation,CancellationToken token)
        {
            sweepOverlayProgress.Text="Проверяем доступность";
            FadeIn(sweepOverlayProgress);
            return StandardTest.Run(name,targets,token,null,(target,row)=>ObserveSweepTarget(generation,target,row));
        }

        void ObserveSweepTarget(int generation,Target target,StandardRow row)
        {
            if (!Window.Dispatcher.CheckAccess()) {
                Window.Dispatcher.BeginInvoke(new Action(()=>ObserveSweepTarget(generation,target,row)));
                return;
            }
            SweepSite site;
            if (!SweepLocked || sweepLock.Cancelling || generation!=sweepGeneration || !sweepSites.TryGetValue(target,out site)) return;
            if (row==null) {
                if (site.Status!=0) return;
                site.Status=1;
                sweepActive++;
                site.State.Text="Проверяется";
                site.State.Foreground=Accent;
                site.Background.Background=(Brush)Window.Resources["RaisedBrush"];
            } else {
                if (site.Status==2) return;
                if (site.Status==1) sweepActive--;
                site.Status=2;
                sweepDone++;
                site.State.Text="Готово";
                site.State.Foreground=Muted;
                site.Background.Background=(Brush)Window.Resources["ContainerBrush"];
                if (pendingTest!=null) TestRow(row);
            }
            FadeIn(site.State);
            RefreshSweepSiteCount();
        }

        void RefreshSweepSiteCount()
        {
            sweepSiteCount.Text="Проверяются: "+sweepActive+" · Готово: "+sweepDone+" из "+sweepSites.Count;
        }
    }
}
