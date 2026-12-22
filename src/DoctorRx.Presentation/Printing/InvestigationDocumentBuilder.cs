using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using DoctorRx.Application.DTOs;
using DoctorRx.Presentation.Behaviors;

namespace DoctorRx.Presentation.Printing;

public static class InvestigationDocumentBuilder
{
    public static readonly FontFamily DefaultDocumentFont = new("pack://application:,,,/DoctorRx;component/Resources/Fonts/#Noto Nastaliq Urdu, Segoe UI, Tahoma");
    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private static readonly SolidColorBrush PrimaryTealDarkBrush = CreateFrozenBrush(0x0F, 0x76, 0x6E);
    private static readonly SolidColorBrush PrimaryTealUltraLightBrush = CreateFrozenBrush(0xCC, 0xFB, 0xF1);
    private static readonly SolidColorBrush SlateDarkestBrush = CreateFrozenBrush(0x0F, 0x17, 0x2A);
    private static readonly SolidColorBrush SlateDarkBrush = CreateFrozenBrush(0x33, 0x41, 0x55);
    private static readonly SolidColorBrush SlateMediumBrush = CreateFrozenBrush(0x64, 0x74, 0x8B);
    private static readonly SolidColorBrush SlateBorderBrush = CreateFrozenBrush(0xE2, 0xE8, 0xF0);
    private static readonly SolidColorBrush BackgroundLightBrush = CreateFrozenBrush(0xF8, 0xFA, 0xFC);

    public static FixedDocument Build(
        InvestigationRequestDetailDto request,
        PrintPaperSize? paperSize = null,
        Thickness? margins = null,
        byte[]? logoBytes = null,
        byte[]? signatureBytes = null)
    {
        if (request == null) throw new ArgumentNullException(nameof(request));

        paperSize ??= PrintPaperSize.A4;
        var effectiveMargins = margins ?? PrintOptions.DefaultMargins;
        double pageWidth = paperSize.WidthWpf;
        double pageHeight = paperSize.HeightWpf;
        double contentWidth = Math.Max(120.0, pageWidth - effectiveMargins.Left - effectiveMargins.Right);
        double bodyRootHeight = Math.Max(160.0, pageHeight - effectiveMargins.Top - effectiveMargins.Bottom);

        var doc = new FixedDocument();
        doc.DocumentPaginator.PageSize = new Size(pageWidth, pageHeight);

        var pageFooterRunList = new List<Run>();
        var blocksToPlace = CreateContentBlocks(request, contentWidth);
        var signatureBlock = CreateSignatureBlock(contentWidth, signatureBytes);

        int currentPageIndex = 0;
        StackPanel currentContentPanel = null!;
        double currentAvailableBodyHeight = 0;

        void StartNewPage(bool isFirst)
        {
            var currentFixedPage = new FixedPage
            {
                Width = pageWidth,
                Height = pageHeight,
                Background = Brushes.White
            };
            TextElement.SetFontFamily(currentFixedPage, DefaultDocumentFont);

            var rootGrid = new Grid
            {
                Width = contentWidth,
                Height = bodyRootHeight,
                Margin = effectiveMargins
            };

            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var header = (FrameworkElement)(isFirst
                ? CreateFirstPageHeader(request, contentWidth, logoBytes)
                : CreateContinuationHeader(request, contentWidth));
            header.Measure(new Size(contentWidth, double.PositiveInfinity));
            Grid.SetRow(header, 0);
            rootGrid.Children.Add(header);

            currentContentPanel = new StackPanel();
            Grid.SetRow(currentContentPanel, 1);
            rootGrid.Children.Add(currentContentPanel);

            var (footerElement, pageRun) = CreateFooter(currentPageIndex + 1, contentWidth);
            footerElement.Measure(new Size(contentWidth, double.PositiveInfinity));
            Grid.SetRow(footerElement, 2);
            rootGrid.Children.Add(footerElement);

            currentAvailableBodyHeight = Math.Max(60.0, bodyRootHeight - header.DesiredSize.Height - footerElement.DesiredSize.Height - 4.0);

            pageFooterRunList.Add(pageRun);
            currentFixedPage.Children.Add(rootGrid);

            var pageContent = new PageContent();
            ((System.Windows.Markup.IAddChild)pageContent).AddChild(currentFixedPage);
            doc.Pages.Add(pageContent);
            currentPageIndex++;
        }

        StartNewPage(isFirst: true);

        double currentBodyHeight = 0;
        signatureBlock.Measure(new Size(contentWidth, double.PositiveInfinity));
        double signatureBlockHeight = signatureBlock.DesiredSize.Height + 8.0;

        for (int i = 0; i < blocksToPlace.Count; i++)
        {
            var block = blocksToPlace[i];
            block.Measure(new Size(contentWidth, double.PositiveInfinity));
            double blockHeight = block.DesiredSize.Height;

            bool isLastBlock = i == blocksToPlace.Count - 1;
            double requiredHeight = blockHeight + (isLastBlock ? signatureBlockHeight : 0);

            if (currentBodyHeight + requiredHeight > currentAvailableBodyHeight && currentBodyHeight > 0)
            {
                StartNewPage(isFirst: false);
                currentBodyHeight = 0;
            }

            currentContentPanel.Children.Add(block);
            currentBodyHeight += blockHeight;
        }

        if (currentBodyHeight + signatureBlockHeight > currentAvailableBodyHeight && currentBodyHeight > 0)
        {
            StartNewPage(isFirst: false);
        }
        currentContentPanel.Children.Add(signatureBlock);

        int totalPages = doc.Pages.Count;
        for (int p = 0; p < totalPages; p++)
        {
            pageFooterRunList[p].Text = $"Page {p + 1} of {totalPages}";
        }

        foreach (var pc in doc.Pages)
        {
            var page = (FixedPage)pc.Child;
            page.Measure(new Size(pageWidth, pageHeight));
            page.Arrange(new Rect(new Point(0, 0), new Size(pageWidth, pageHeight)));
            page.UpdateLayout();
        }

        return doc;
    }

    private static UIElement CreateFirstPageHeader(InvestigationRequestDetailDto request, double width, byte[]? logoBytes)
    {
        var border = new Border
        {
            BorderBrush = PrimaryTealDarkBrush,
            BorderThickness = new Thickness(0, 0, 0, 2),
            Padding = new Thickness(0, 0, 0, 12),
            Margin = new Thickness(0, 0, 0, 12),
            Width = width
        };

        var rootGrid = new Grid();
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var topGrid = new Grid();
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        if (logoBytes != null && logoBytes.Length > 0)
        {
            var logoImg = CreateBitmapImage(logoBytes);
            if (logoImg != null)
            {
                var logoControl = new Image
                {
                    Source = logoImg,
                    MaxWidth = 76,
                    MaxHeight = 58,
                    Stretch = Stretch.Uniform,
                    Margin = new Thickness(0, 0, 12, 0),
                    VerticalAlignment = VerticalAlignment.Top
                };
                Grid.SetColumn(logoControl, 0);
                topGrid.Children.Add(logoControl);
            }
        }

        var docPanel = new StackPanel();
        Grid.SetColumn(docPanel, 1);
        docPanel.Children.Add(new TextBlock
        {
            Text = request.ClinicName ?? "Medical Clinic",
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            Foreground = PrimaryTealDarkBrush,
            TextWrapping = TextWrapping.Wrap
        });
        docPanel.Children.Add(new TextBlock
        {
            Text = request.DoctorName ?? "Doctor",
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 2, 0, 0),
            TextWrapping = TextWrapping.Wrap
        });

        if (!string.IsNullOrWhiteSpace(request.DoctorQualification))
        {
            docPanel.Children.Add(new TextBlock
            {
                Text = request.DoctorQualification,
                FontSize = 11,
                Foreground = SlateMediumBrush,
                TextWrapping = TextWrapping.Wrap
            });
        }
        if (!string.IsNullOrWhiteSpace(request.DoctorSpecialization))
        {
            docPanel.Children.Add(new TextBlock
            {
                Text = request.DoctorSpecialization,
                FontSize = 11,
                Foreground = SlateMediumBrush,
                TextWrapping = TextWrapping.Wrap
            });
        }
        if (!string.IsNullOrWhiteSpace(request.DoctorRegistration))
        {
            docPanel.Children.Add(new TextBlock
            {
                Text = $"Reg: {request.DoctorRegistration}",
                FontSize = 11,
                Foreground = SlateMediumBrush
            });
        }
        topGrid.Children.Add(docPanel);

        var reqMetaPanel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12, 0, 0, 0) };
        var localIssued = request.CreatedAtUtc.ToLocalTime();
        reqMetaPanel.Children.Add(new TextBlock
        {
            Text = $"Issued: {localIssued:dd MMM yyyy h:mm tt}",
            FontWeight = FontWeights.SemiBold,
            FontSize = 11
        });
        reqMetaPanel.Children.Add(new TextBlock
        {
            Text = $"Requisition # {request.RequestNumber}",
            FontSize = 11,
            Foreground = SlateMediumBrush,
            Margin = new Thickness(0, 2, 0, 0)
        });
        Grid.SetColumn(reqMetaPanel, 2);
        topGrid.Children.Add(reqMetaPanel);

        Grid.SetRow(topGrid, 0);
        rootGrid.Children.Add(topGrid);

        var patBorder = new Border
        {
            Background = BackgroundLightBrush,
            BorderBrush = SlateBorderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(10, 6, 10, 6),
            Margin = new Thickness(0, 10, 0, 0)
        };

        var patGrid = new Grid();
        patGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        patGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        patGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        patGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });

        var pNamePanel = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        pNamePanel.Children.Add(new TextBlock { Text = "Patient Name", FontSize = 9, Foreground = SlateMediumBrush });
        var patientNameText = new TextBlock
        {
            Text = request.PatientName,
            FontWeight = FontWeights.Bold,
            FontSize = 13,
            LineHeight = 24,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            TextWrapping = TextWrapping.Wrap
        };
        if (AutoFlowDirection.IsUrduOrArabic(patientNameText.Text))
        {
            patientNameText.FlowDirection = FlowDirection.RightToLeft;
            patientNameText.TextAlignment = TextAlignment.Right;
        }
        pNamePanel.Children.Add(patientNameText);
        Grid.SetColumn(pNamePanel, 0);
        patGrid.Children.Add(pNamePanel);

        if (!string.IsNullOrWhiteSpace(request.PatientAge))
        {
            var pAgePanel = new StackPanel();
            pAgePanel.Children.Add(new TextBlock { Text = "Age", FontSize = 9, Foreground = SlateMediumBrush });
            pAgePanel.Children.Add(new TextBlock { Text = request.PatientAge, FontWeight = FontWeights.SemiBold, FontSize = 12 });
            Grid.SetColumn(pAgePanel, 1);
            patGrid.Children.Add(pAgePanel);
        }

        var pGenPanel = new StackPanel();
        pGenPanel.Children.Add(new TextBlock { Text = "Gender", FontSize = 9, Foreground = SlateMediumBrush });
        pGenPanel.Children.Add(new TextBlock { Text = request.PatientGender.ToString(), FontWeight = FontWeights.SemiBold, FontSize = 12 });
        Grid.SetColumn(pGenPanel, 2);
        patGrid.Children.Add(pGenPanel);

        var pMrnPanel = new StackPanel();
        pMrnPanel.Children.Add(new TextBlock { Text = "Record #", FontSize = 9, Foreground = SlateMediumBrush });
        var recNum = string.IsNullOrWhiteSpace(request.PatientRecordNumber)
            ? DoctorRx.Application.Services.MedicineInstructionFormatter.FormatRecordNumber(request.PatientId)
            : request.PatientRecordNumber;
        pMrnPanel.Children.Add(new TextBlock { Text = recNum, FontWeight = FontWeights.SemiBold, FontSize = 12 });
        Grid.SetColumn(pMrnPanel, 3);
        patGrid.Children.Add(pMrnPanel);

        patBorder.Child = patGrid;
        Grid.SetRow(patBorder, 1);
        rootGrid.Children.Add(patBorder);

        border.Child = rootGrid;
        return border;
    }

    private static UIElement CreateContinuationHeader(InvestigationRequestDetailDto request, double width)
    {
        var border = new Border
        {
            BorderBrush = PrimaryTealDarkBrush,
            BorderThickness = new Thickness(0, 0, 0, 1.5),
            Padding = new Thickness(0, 0, 0, 6),
            Margin = new Thickness(0, 0, 0, 10),
            Width = width
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        grid.Children.Add(new TextBlock
        {
            Text = $"{request.ClinicName ?? "Clinic"} - {request.DoctorName ?? "Doctor"}",
            FontWeight = FontWeights.Bold,
            FontSize = 11,
            Foreground = PrimaryTealDarkBrush,
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        var rightText = new TextBlock
        {
            Text = $"Patient: {request.PatientName} | Req # {request.RequestNumber}",
            FontSize = 11,
            Foreground = SlateDarkBrush,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(12, 0, 0, 0)
        };
        Grid.SetColumn(rightText, 1);
        grid.Children.Add(rightText);

        border.Child = grid;
        return border;
    }

    private static (FrameworkElement Footer, Run PageRun) CreateFooter(int initialPage, double width)
    {
        var grid = new Grid { Margin = new Thickness(0, 8, 0, 0), Width = width };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var leftText = new TextBlock
        {
            Text = string.Empty,
            FontSize = 9,
            Foreground = SlateMediumBrush,
            VerticalAlignment = VerticalAlignment.Bottom
        };
        grid.Children.Add(leftText);

        var pageRun = new Run($"Page {initialPage} of 1");
        var rightText = new TextBlock
        {
            FontSize = 9,
            FontWeight = FontWeights.SemiBold,
            Foreground = SlateDarkBrush,
            VerticalAlignment = VerticalAlignment.Bottom
        };
        rightText.Inlines.Add(pageRun);
        Grid.SetColumn(rightText, 1);
        grid.Children.Add(rightText);

        return (grid, pageRun);
    }

    private static List<UIElement> CreateContentBlocks(InvestigationRequestDetailDto request, double width)
    {
        var blocks = new List<UIElement>();

        if (!string.IsNullOrWhiteSpace(request.ClinicalNotes))
        {
            var notesBorder = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xFA, 0xFA, 0xFA)),
                BorderBrush = SlateBorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(0, 0, 0, 10),
                Width = width
            };

            var notesPanel = new StackPanel();
            notesPanel.Children.Add(new TextBlock
            {
                Text = "Clinical Notes / Indication:",
                FontWeight = FontWeights.SemiBold,
                Foreground = SlateDarkBrush,
                FontSize = 10
            });
            notesPanel.Children.Add(new TextBlock
            {
                Text = request.ClinicalNotes,
                FontSize = 11,
                Foreground = SlateDarkestBrush,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 0)
            });

            notesBorder.Child = notesPanel;
            blocks.Add(notesBorder);
        }

        var invHeaderGrid = new Grid { Margin = new Thickness(0, 4, 0, 8), Width = width };
        invHeaderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        invHeaderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        invHeaderGrid.Children.Add(new Border
        {
            Width = 24,
            Height = 24,
            Background = PrimaryTealUltraLightBrush,
            CornerRadius = new CornerRadius(12),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = "Dx",
                FontWeight = FontWeights.Bold,
                Foreground = PrimaryTealDarkBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 11
            }
        });

        var invHeadingText = new TextBlock
        {
            Text = "Diagnostic Investigations Requested",
            FontWeight = FontWeights.Bold,
            FontSize = 13,
            Foreground = SlateDarkestBrush,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0)
        };
        Grid.SetColumn(invHeadingText, 1);
        invHeaderGrid.Children.Add(invHeadingText);
        blocks.Add(invHeaderGrid);

        if (request.Items != null)
        {
            foreach (var item in request.Items)
            {
                var itemBorder = new Border
                {
                    BorderBrush = SlateBorderBrush,
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    Padding = new Thickness(0, 6, 0, 6),
                    Margin = new Thickness(0, 0, 0, 2),
                    Width = width
                };

                var itemGrid = new Grid();
                itemGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
                itemGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                itemGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                itemGrid.Children.Add(new TextBlock
                {
                    Text = $"{item.DisplayOrder}.",
                    FontWeight = FontWeights.Bold,
                    Foreground = PrimaryTealDarkBrush,
                    FontSize = 12
                });

                var detailPanel = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
                detailPanel.Children.Add(new TextBlock
                {
                    Text = item.InvestigationName,
                    FontWeight = FontWeights.Bold,
                    FontSize = 13,
                    Foreground = SlateDarkestBrush,
                    TextWrapping = TextWrapping.Wrap
                });

                if (!string.IsNullOrWhiteSpace(item.FormattedDetails))
                {
                    detailPanel.Children.Add(new TextBlock
                    {
                        Text = item.FormattedDetails,
                        Foreground = SlateDarkBrush,
                        FontSize = 11,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 2, 0, 0)
                    });
                }

                if (!string.IsNullOrWhiteSpace(item.SpecificInstructions))
                {
                    var instBlock = new TextBlock
                    {
                        Text = item.SpecificInstructions,
                        Foreground = PrimaryTealDarkBrush,
                        FontSize = 12,
                        LineHeight = 28,
                        LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 2, 0, 0)
                    };
                    if (AutoFlowDirection.IsUrduOrArabic(item.SpecificInstructions))
                    {
                        instBlock.FlowDirection = FlowDirection.RightToLeft;
                        instBlock.TextAlignment = TextAlignment.Right;
                    }
                    detailPanel.Children.Add(instBlock);
                }

                Grid.SetColumn(detailPanel, 1);
                itemGrid.Children.Add(detailPanel);

                var catBlock = new TextBlock
                {
                    Text = item.Category,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = SlateMediumBrush,
                    FontSize = 11,
                    VerticalAlignment = VerticalAlignment.Top
                };
                Grid.SetColumn(catBlock, 2);
                itemGrid.Children.Add(catBlock);

                itemBorder.Child = itemGrid;
                blocks.Add(itemBorder);
            }
        }

        if (!string.IsNullOrWhiteSpace(request.Instructions))
        {
            var paragraphs = PrescriptionDocumentBuilder.SplitTextIntoParagraphs(request.Instructions);
            for (int pIdx = 0; pIdx < paragraphs.Count; pIdx++)
            {
                bool isFirstPara = pIdx == 0;
                bool isLastPara = pIdx == paragraphs.Count - 1;

                var instBorder = new Border
                {
                    Background = BackgroundLightBrush,
                    BorderBrush = SlateBorderBrush,
                    BorderThickness = new Thickness(1, isFirstPara ? 1 : 0, 1, isLastPara ? 1 : 0),
                    CornerRadius = new CornerRadius(
                        isFirstPara ? 4 : 0,
                        isFirstPara ? 4 : 0,
                        isLastPara ? 4 : 0,
                        isLastPara ? 4 : 0),
                    Padding = new Thickness(10, isFirstPara ? 8 : 2, 10, isLastPara ? 8 : 2),
                    Margin = new Thickness(0, isFirstPara ? 10 : 0, 0, 0),
                    Width = width
                };

                var instPanel = new StackPanel();
                if (isFirstPara)
                {
                    instPanel.Children.Add(new TextBlock
                    {
                        Text = "Special Patient Instructions / ضروری ہدایات:",
                        FontWeight = FontWeights.Bold,
                        Foreground = SlateDarkestBrush,
                        FontSize = 11,
                        Margin = new Thickness(0, 0, 0, 3)
                    });
                }

                var instText = new TextBlock
                {
                    Text = paragraphs[pIdx],
                    FontSize = 12,
                    LineHeight = 28,
                    LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                    TextWrapping = TextWrapping.Wrap
                };
                if (AutoFlowDirection.IsUrduOrArabic(paragraphs[pIdx]))
                {
                    instText.FlowDirection = FlowDirection.RightToLeft;
                    instText.TextAlignment = TextAlignment.Right;
                }
                instPanel.Children.Add(instText);

                instBorder.Child = instPanel;
                blocks.Add(instBorder);
            }
        }

        return blocks;
    }

    private static UIElement CreateSignatureBlock(double width, byte[]? signatureBytes)
    {
        var grid = new Grid
        {
            Margin = new Thickness(0, 20, 0, 0),
            Width = width
        };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(180) });

        var sigPanel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
        if (signatureBytes != null && signatureBytes.Length > 0)
        {
            var sigImg = CreateBitmapImage(signatureBytes);
            if (sigImg != null)
            {
                sigPanel.Children.Add(new Image
                {
                    Source = sigImg,
                    MaxWidth = 140,
                    MaxHeight = 46,
                    Stretch = Stretch.Uniform,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 0, 0, 4)
                });
            }
        }

        sigPanel.Children.Add(new Line
        {
            X1 = 0,
            X2 = 160,
            Stroke = SlateBorderBrush,
            StrokeThickness = 1,
            Margin = new Thickness(0, 0, 0, 4)
        });
        sigPanel.Children.Add(new TextBlock
        {
            Text = "Doctor Signature / Stamp",
            FontSize = 9,
            Foreground = SlateMediumBrush,
            HorizontalAlignment = HorizontalAlignment.Center
        });

        Grid.SetColumn(sigPanel, 1);
        grid.Children.Add(sigPanel);

        return grid;
    }

    private static System.Windows.Media.Imaging.BitmapImage? CreateBitmapImage(byte[] bytes)
    {
        try
        {
            var img = new System.Windows.Media.Imaging.BitmapImage();
            using var ms = new System.IO.MemoryStream(bytes);
            img.BeginInit();
            img.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            img.StreamSource = ms;
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch
        {
            return null;
        }
    }
}
