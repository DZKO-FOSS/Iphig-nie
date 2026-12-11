// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using BnfNouveautes.App.Couvertures;
using BnfNouveautes.Core.Models;

namespace BnfNouveautes.App;

/// <summary>
/// Animations de l'ajout au panier : la couverture s'envole en tournoyant jusqu'à l'onglet du panier choisi,
/// un « +1 » s'élève, le compteur rebondit et des confettis aux couleurs du panier éclatent.
/// Tout se dessine sur le calque transparent <c>Calque</c>, qui ne capte pas la souris.
/// </summary>
public partial class MainWindow
{
    private static readonly Color[] CouleursConfettis =
    {
        Color.FromRgb(0xE8, 0x59, 0x0C), Color.FromRgb(0xFF, 0xD4, 0x3B), Color.FromRgb(0x1F, 0x4E, 0x79),
        Color.FromRgb(0x2F, 0x9E, 0x44), Color.FromRgb(0xE6, 0x49, 0x80), Color.FromRgb(0x4D, 0xAB, 0xF7),
    };

    private readonly Random _hasard = new();

    private static Duration Ms(double ms) => new(TimeSpan.FromMilliseconds(ms));
    private static KeyTime Kt(double ms) => KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms));

    /// <summary>Petite carte (couverture ou emplacement neutre) qui vole de la ligne jusqu'au panier.</summary>
    private void FaireVolerCouverture(Book livre, Point depart, Point arrivee, Action alArrivee)
    {
        const double L = 48, H = 68, Duree = 850;

        var carte = new Grid { Width = L, Height = H, RenderTransformOrigin = new Point(0.5, 0.5) };
        carte.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0xEC, 0xEF, 0xF3)),
            CornerRadius = new CornerRadius(3),
            Child = new TextBlock
            {
                Text = "", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 20,
                Foreground = new SolidColorBrush(Color.FromRgb(0xA9, 0xB2, 0xBF)),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        });
        var image = new Image { Stretch = Stretch.UniformToFill, Margin = new Thickness(2) };
        CouvertureImage.SetLargeur(image, 80); // même taille que la grille : déjà en mémoire, affichage immédiat
        CouvertureImage.SetLivre(image, livre);
        carte.Children.Add(image);
        carte.Children.Add(new Border { BorderBrush = Brushes.White, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(3) });
        carte.Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 4, Opacity = 0.45 };

        var echelle = new ScaleTransform();
        var rotation = new RotateTransform();
        var deplacement = new TranslateTransform(depart.X, depart.Y);
        carte.RenderTransform = new TransformGroup { Children = { echelle, rotation, deplacement } };
        Canvas.SetLeft(carte, -L / 2);
        Canvas.SetTop(carte, -H / 2);
        Calque.Children.Add(carte);

        // Trajectoire en arc : l'horizontale part vite, la verticale accélère à la fin.
        var x = new DoubleAnimation(depart.X, arrivee.X, Ms(Duree)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut } };
        var y = new DoubleAnimation(depart.Y, arrivee.Y, Ms(Duree)) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseIn, Amplitude = 0.6 } };

        // « Pop » au départ, puis rétrécit en approchant du panier.
        var taille = new DoubleAnimationUsingKeyFrames();
        taille.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, Kt(0)));
        taille.KeyFrames.Add(new EasingDoubleKeyFrame(1.6, Kt(170), new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.8 }));
        taille.KeyFrames.Add(new EasingDoubleKeyFrame(0.25, Kt(Duree), new QuadraticEase { EasingMode = EasingMode.EaseIn }));

        // Petite inclinaison, puis une vrille.
        var angle = new DoubleAnimationUsingKeyFrames();
        angle.KeyFrames.Add(new EasingDoubleKeyFrame(0, Kt(0)));
        angle.KeyFrames.Add(new EasingDoubleKeyFrame(-15, Kt(170)));
        angle.KeyFrames.Add(new EasingDoubleKeyFrame(360, Kt(Duree), new CubicEase { EasingMode = EasingMode.EaseIn }));

        var opacite = new DoubleAnimationUsingKeyFrames();
        opacite.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, Kt(0)));
        opacite.KeyFrames.Add(new LinearDoubleKeyFrame(1, Kt(Duree * 0.8)));
        opacite.KeyFrames.Add(new LinearDoubleKeyFrame(0.3, Kt(Duree)));

        y.Completed += (_, _) =>
        {
            Calque.Children.Remove(carte);
            alArrivee();
        };

        deplacement.BeginAnimation(TranslateTransform.XProperty, x);
        deplacement.BeginAnimation(TranslateTransform.YProperty, y);
        echelle.BeginAnimation(ScaleTransform.ScaleXProperty, taille);
        echelle.BeginAnimation(ScaleTransform.ScaleYProperty, taille);
        rotation.BeginAnimation(RotateTransform.AngleProperty, angle);
        carte.BeginAnimation(UIElement.OpacityProperty, opacite);
    }

    /// <summary>« +1 » de la couleur du panier, qui s'élève depuis le livre cliqué.</summary>
    private void AfficherPlusUn(Point position, Color couleur)
    {
        var texte = new TextBlock
        {
            Text = "+1", FontSize = 30, FontWeight = FontWeights.ExtraBold,
            Foreground = new SolidColorBrush(couleur),
            Effect = new DropShadowEffect { Color = Colors.White, BlurRadius = 6, ShadowDepth = 0, Opacity = 1 },
        };
        var deplacement = new TranslateTransform(position.X + 30, position.Y - 22);
        texte.RenderTransform = deplacement;
        Calque.Children.Add(texte);

        var monte = new DoubleAnimation(position.Y - 22, position.Y - 95, Ms(900)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
        var opacite = new DoubleAnimationUsingKeyFrames();
        opacite.KeyFrames.Add(new LinearDoubleKeyFrame(1, Kt(500)));
        opacite.KeyFrames.Add(new LinearDoubleKeyFrame(0, Kt(900)));
        monte.Completed += (_, _) => Calque.Children.Remove(texte);

        deplacement.BeginAnimation(TranslateTransform.YProperty, monte);
        texte.BeginAnimation(UIElement.OpacityProperty, opacite);
    }

    /// <summary>Le compteur de l'onglet du panier grossit, rebondit et flashe en jaune ; l'icône du panier gigote.</summary>
    private void RebondirBadge(Border? badge, TextBlock? icone, Color couleur)
    {
        // Les transformations déclarées dans un modèle (DataTemplate) sont gelées et partagées entre les onglets :
        // chaque élément animé reçoit donc la sienne, modifiable.
        if (badge != null && badge.RenderTransform is not ScaleTransform { IsFrozen: false })
            badge.RenderTransform = new ScaleTransform(1, 1);
        if (icone != null && icone.RenderTransform is not RotateTransform { IsFrozen: false })
            icone.RenderTransform = new RotateTransform(0);

        if (badge?.RenderTransform is ScaleTransform echelle)
        {
            var rebond = new DoubleAnimationUsingKeyFrames();
            rebond.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, Kt(0)));
            rebond.KeyFrames.Add(new EasingDoubleKeyFrame(1.9, Kt(130), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
            rebond.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, Kt(750), new ElasticEase { Oscillations = 2, Springiness = 3 }));
            echelle.BeginAnimation(ScaleTransform.ScaleXProperty, rebond);
            echelle.BeginAnimation(ScaleTransform.ScaleYProperty, rebond);
        }

        if (badge != null)
        {
            // Flash jaune puis retour à la couleur du panier ; la liaison à la couleur est rétablie ensuite
            // (pour suivre un changement de couleur ultérieur).
            var liaison = System.Windows.Data.BindingOperations.GetBindingBase(badge, Border.BackgroundProperty);
            var fond = new SolidColorBrush(couleur);
            badge.Background = fond;
            var flash = new ColorAnimation(Color.FromRgb(0xFF, 0xC1, 0x07), couleur, Ms(700));
            flash.Completed += (_, _) => { if (liaison != null) badge.SetBinding(Border.BackgroundProperty, liaison); };
            fond.BeginAnimation(SolidColorBrush.ColorProperty, flash);
        }

        if (icone?.RenderTransform is RotateTransform rotation)
        {
            var gigote = new DoubleAnimationUsingKeyFrames();
            double[] angles = { 0, -28, 22, -14, 8, -3, 0 };
            for (int i = 0; i < angles.Length; i++) gigote.KeyFrames.Add(new EasingDoubleKeyFrame(angles[i], Kt(i * 80)));
            rotation.BeginAnimation(RotateTransform.AngleProperty, gigote);
        }
    }

    /// <summary>Petite gerbe de confettis aux couleurs du panier autour de son onglet.</summary>
    private void LancerConfettis(Point centre, Color teinte)
    {
        Color Melange(Color a, Color b, double t) => Color.FromRgb(
            (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
        var palette = new[]
        {
            teinte, teinte, Melange(teinte, Colors.White, 0.45), Melange(teinte, Colors.Black, 0.25),
            CouleursConfettis[1], // un peu d'or pour la fête
        };
        for (int i = 0; i < 26; i++)
        {
            var couleur = new SolidColorBrush(palette[_hasard.Next(palette.Length)]);
            Shape piece = _hasard.Next(3) == 0
                ? new Ellipse { Width = 7, Height = 7, Fill = couleur }
                : new Rectangle { Width = 5, Height = 10, Fill = couleur, RadiusX = 1, RadiusY = 1 };
            Canvas.SetLeft(piece, -piece.Width / 2);
            Canvas.SetTop(piece, -piece.Height / 2);

            var rotation = new RotateTransform(_hasard.Next(360));
            var deplacement = new TranslateTransform(centre.X, centre.Y);
            piece.RenderTransformOrigin = new Point(0.5, 0.5);
            piece.RenderTransform = new TransformGroup { Children = { rotation, deplacement } };
            Calque.Children.Add(piece);

            double duree = 900 + _hasard.Next(500);
            double angleTir = _hasard.NextDouble() * Math.PI; // vers le bas et les côtés (l'onglet est en haut de la fenêtre)
            double portee = 40 + _hasard.NextDouble() * 90;
            double dx = Math.Cos(angleTir) * portee * 1.4;
            double dy = Math.Sin(angleTir) * portee * 0.6;

            var x = new DoubleAnimation(centre.X, centre.X + dx, Ms(duree)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
            var y = new DoubleAnimationUsingKeyFrames();
            y.KeyFrames.Add(new EasingDoubleKeyFrame(centre.Y, Kt(0)));
            y.KeyFrames.Add(new EasingDoubleKeyFrame(centre.Y + dy - 18, Kt(duree * 0.35), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
            y.KeyFrames.Add(new EasingDoubleKeyFrame(centre.Y + dy + 70, Kt(duree), new QuadraticEase { EasingMode = EasingMode.EaseIn })); // gravité
            var tourne = new DoubleAnimation(rotation.Angle, rotation.Angle + (_hasard.Next(2) == 0 ? -1 : 1) * (360 + _hasard.Next(540)), Ms(duree));
            var opacite = new DoubleAnimationUsingKeyFrames();
            opacite.KeyFrames.Add(new LinearDoubleKeyFrame(1, Kt(duree * 0.6)));
            opacite.KeyFrames.Add(new LinearDoubleKeyFrame(0, Kt(duree)));
            x.Completed += (_, _) => Calque.Children.Remove(piece);

            deplacement.BeginAnimation(TranslateTransform.XProperty, x);
            deplacement.BeginAnimation(TranslateTransform.YProperty, y);
            rotation.BeginAnimation(RotateTransform.AngleProperty, tourne);
            piece.BeginAnimation(UIElement.OpacityProperty, opacite);
        }
    }

}
