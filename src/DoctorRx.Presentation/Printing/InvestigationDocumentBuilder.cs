using System;
using System.Collections.Generic;
using System.Globalization;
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
    private static readonly FontFamily DefaultDocumentFont = new("pack://application:,,,/DoctorRx.Presentation;component/Resources/Fonts/#Noto Nastaliq Urdu, Segoe UI, Tahoma");
    private static readonly SolidColorBrush PrimaryTealDarkBrush = new(Color.FromRgb(0x0F, 0x76, 0x6E));
    private static readonly SolidColorBrush PrimaryTealUltraLightBrush = new(Color.FromRgb(0xCC, 0xFB, 0xF1));
    private static readonly SolidColorBrush SlateDarkestBrush = new(Color.FromRgb(0x0F, 0x17, 0x2A));
    private static readonly SolidColorBrush SlateDarkBrush = new(Color.FromRgb(0x33, 0x41, 0x55));
    private static readonly SolidColorBrush SlateMediumBrush = new(Color.FromRgb(0x64, 0x74, 0x8B));
    private static readonly SolidColorBrush SlateBorderBrush = new(Color.FromRgb(0xE2, 0xE8, 0xF0));
    private static readonly SolidColorBrush BackgroundLightBrush = new(Color.FromRgb(0xF8, 0xFA, 0xFC));

    public static FixedDocument Build(InvestigationRequestDetailDto request, PrintPaperSize? paperSize = null)
    {
        paperSize ??= PrintPaperSize.A4;
        double pageWidth = paperSize.WidthWpf;
        double pageHeight = paperSize.HeightWpf;

        const double marginX = 36.0;
        const double marginY = 32.0;
        double contentWidth = pageWidth - (marginX * 2);

        var doc = new FixedDocument();
        doc.DocumentPaginator.PageSize = new Size(pageWidth, pageHeight);

        var pagePanels = new List<StackPanel>();
        var pageFooterRunList = new List<Run>();

        var blocksToPlace = CreateContentBlocks(request, contentWidth);
        var signatureBlock = CreateSignatureBlock(contentWidth);

        const double footerHeight = 40.0;

        int currentPageIndex = 0;
        FixedPage currentFixedPage;
        StackPanel currentContentPanel;

        void StartNewPage(bool isFirst)
        {
            currentFixedPage = new FixedPage
            {
                Width = pageWidth,
                Height = pageHeight,
                Background = Brushes.White
            };
            TextElement.SetFontFamily(currentFixedPage, DefaultDocumentFont);

            var rootGrid = new Grid
            {
                Width = contentWidth,
                Height = pageHeight - (marginY * 2),
                Margin = new Thickness(marginX, marginY, marginX, marginY)
            };

            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            UIElement header = isFirst
                ? CreateFirstPageHeader(request, contentWidth)
                : CreateContinuationHeader(request, contentWidth);

            Grid.SetRow((FrameworkElement)header, 0);
            rootGrid.Children.Add(header);

            currentContentPanel = new StackPanel();
            Grid.SetRow(currentContentPanel, 1);
            rootGrid.Children.Add(currentContentPanel);

            var (footerElement, pageRun) = CreateFooter(request, currentPageIndex + 1);
            Grid.SetRow((FrameworkElement)footerElement, 2);
            rootGrid.Children.Add(footerElement);

            pageFooterRunList.Add(pageRun);
            pagePanels.Add(currentContentPanel);

            currentFixedPage.Children.Add(rootGrid);

            var pageContent = new PageContent();
            ((System.Windows.Markup.IAddChild)pageContent).AddChild(currentFixedPage);
            doc.Pages.Add(pageContent);
            currentPageIndex++;
        }

        StartNewPage(isFirst: true);

        double AvailableBodyHeight(bool isFirst)
        {
            double headerH = isFirst ? 175.0 : 65.0;
            return (pageHeight - (marginY * 2)) - headerH - footerHeight;
        }

        double currentBodyHeight = 0;
        double availableHeight = AvailableBodyHeight(isFirst: true);

        signatureBlock.Measure(new Size(contentWidth, double.PositiveInfinity));
        double signatureBlockHeight = signatureBlock.DesiredSize.Height + 16.0;

        for (int i = 0; i < blocksToPlace.Count; i++)
        {
            var block = blocksToPlace[i];
            block.Measure(new Size(contentWidth, double.PositiveInfinity));
            double blockHeight = block.DesiredSize.Height;

            bool isLastBlock = (i == blocksToPlace.Count - 1);
            double requiredHeight = blockHeight;

            if (isLastBlock)
            {
                requiredHeight += signatureBlockHeight;
            }

            if (currentBodyHeight + requiredHeight > availableHeight && currentBodyHeight > 0)
            {
                StartNewPage(isFirst: false);
                availableHeight = AvailableBodyHeight(isFirst: false);
                currentBodyHeight = 0;
            }

            currentContentPanel.Children.Add(block);
            currentBodyHeight += blockHeight;
        }

        if (currentBodyHeight + signatureBlockHeight > availableHeight && currentBodyHeight > 0)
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

    private static UIElement CreateFirstPageHeader(InvestigationRequestDetailDto request, double width)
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
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var docPanel = new StackPanel();
        var clinicText = new TextBlock
        {
            Text = request.ClinicName ?? "Medical Clinic",
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            Foreground = PrimaryTealDarkBrush
        };
        var docName = new TextBlock
        {
            Text = request.DoctorName ?? "Doctor",
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 2, 0, 0)
        };
        var docQual = new TextBlock
        {
            Text = request.DoctorQualification ?? string.Empty,
            FontSize = 11,
            Foreground = SlateMediumBrush
        };
        var docSpec = new TextBlock
        {
            Text = request.DoctorSpecialization ?? string.Empty,
            FontSize = 11,
            Foreground = SlateMediumBrush
        };
        var docReg = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(request.DoctorRegistration) ? string.Empty : $"Reg: {request.DoctorRegistration}",
            FontSize = 11,
            Foreground = SlateMediumBrush
        };

        docPanel.Children.Add(clinicText);
        docPanel.Children.Add(docName);
        if (!string.IsNullOrWhiteSpace(docQual.Text)) docPanel.Children.Add(docQual);
        if (!string.IsNullOrWhiteSpace(docSpec.Text)) docPanel.Children.Add(docSpec);
        if (!string.IsNullOrWhiteSpace(docReg.Text)) docPanel.Children.Add(docReg);
        topGrid.Children.Add(docPanel);

        var reqMetaPanel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        var dateText = new TextBlock
        {
            Text = $"Date: {request.RequestDate:dd MMM yyyy}",
            FontWeight = FontWeights.SemiBold,
            FontSize = 12
        };
        var numText = new TextBlock
        {
            Text = $"Requisition # {request.RequestNumber}",
            FontSize = 11,
            Foreground = SlateMediumBrush,
            Margin = new Thickness(0, 2, 0, 0)
        };
        reqMetaPanel.Children.Add(dateText);
        reqMetaPanel.Children.Add(numText);
        Grid.SetColumn(reqMetaPanel, 1);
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

        var pNamePanel = new StackPanel();
        pNamePanel.Children.Add(new TextBlock { Text = "Patient Name", FontSize = 9, Foreground = SlateMediumBrush });
        pNamePanel.Children.Add(new TextBlock { Text = request.PatientName, FontWeight = FontWeights.Bold, FontSize = 13 });
        Grid.SetColumn(pNamePanel, 0);
        patGrid.Children.Add(pNamePanel);

        var pAgePanel = new StackPanel();
        pAgePanel.Children.Add(new TextBlock { Text = "Age", FontSize = 9, Foreground = SlateMediumBrush });
        pAgePanel.Children.Add(new TextBlock { Text = request.PatientAge, FontWeight = FontWeights.SemiBold, FontSize = 12 });
        Grid.SetColumn(pAgePanel, 1);
        patGrid.Children.Add(pAgePanel);

        var pGenPanel = new StackPanel();
        pGenPanel.Children.Add(new TextBlock { Text = "Gender", FontSize = 9, Foreground = SlateMediumBrush });
        pGenPanel.Children.Add(new TextBlock { Text = request.PatientGender.ToString(), FontWeight = FontWeights.SemiBold, FontSize = 12 });
        Grid.SetColumn(pGenPanel, 2);
        patGrid.Children.Add(pGenPanel);

        var pMrnPanel = new StackPanel();
        pMrnPanel.Children.Add(new TextBlock { Text = "MRN", FontSize = 9, Foreground = SlateMediumBrush });
        pMrnPanel.Children.Add(new TextBlock { Text = request.PatientRecordNumber, FontWeight = FontWeights.SemiBold, FontSize = 12 });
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

        var leftPanel = new StackPanel { Orientation = Orientation.Horizontal };
        leftPanel.Children.Add(new TextBlock
        {
            Text = $"{request.ClinicName ?? "Clinic"} - {request.DoctorName ?? "Doctor"}",
            FontWeight = FontWeights.Bold,
            FontSize = 11,
            Foreground = PrimaryTealDarkBrush
        });
        grid.Children.Add(leftPanel);

        var rightPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        rightPanel.Children.Add(new TextBlock
        {
            Text = $"Patient: {request.PatientName} | Req # {request.RequestNumber}",
            FontSize = 11,
            Foreground = SlateDarkBrush
        });
        Grid.SetColumn(rightPanel, 1);
        grid.Children.Add(rightPanel);

        border.Child = grid;
        return border;
    }

    private static (UIElement Footer, Run PageRun) CreateFooter(InvestigationRequestDetailDto request, int initialPage)
    {
        var grid = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var leftText = new TextBlock
        {
            Text = $"Issued electronically via DoctorRx - {DateTime.UtcNow:yyyy-MM-dd}",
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

        // Header for Investigations
        var invHeaderGrid = new Grid { Margin = new Thickness(0, 4, 0, 8), Width = width };
        invHeaderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        invHeaderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var invBadge = new Border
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
        };
        invHeaderGrid.Children.Add(invBadge);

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

        // Test items
        if (request.Items != null)
        {
            for (int i = 0; i < request.Items.Count; i++)
            {
                var item = request.Items[i];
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
                var namePanel = new StackPanel { Orientation = Orientation.Horizontal };
                namePanel.Children.Add(new TextBlock
                {
                    Text = item.InvestigationName,
                    FontWeight = FontWeights.Bold,
                    FontSize = 13,
                    Foreground = SlateDarkestBrush,
                    Margin = new Thickness(0, 0, 6, 0)
                });
                detailPanel.Children.Add(namePanel);

                if (!string.IsNullOrWhiteSpace(item.FormattedDetails))
                {
                    detailPanel.Children.Add(new TextBlock
                    {
                        Text = item.FormattedDetails,
                        Foreground = SlateDarkBrush,
                        FontSize = 11,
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
                        LineHeight = 24,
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
            var instBorder = new Border
            {
                Background = BackgroundLightBrush,
                BorderBrush = SlateBorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 10, 0, 0),
                Width = width
            };

            var instPanel = new StackPanel();
            instPanel.Children.Add(new TextBlock
            {
                Text = "Special Patient Instructions / ضروری ہدایات:",
                FontWeight = FontWeights.Bold,
                Foreground = SlateDarkestBrush,
                FontSize = 11,
                Margin = new Thickness(0, 0, 0, 3)
            });

            var instText = new TextBlock
            {
                Text = request.Instructions,
                FontSize = 12,
                LineHeight = 24,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                TextWrapping = TextWrapping.Wrap
            };
            if (AutoFlowDirection.IsUrduOrArabic(request.Instructions))
            {
                instText.FlowDirection = FlowDirection.RightToLeft;
                instText.TextAlignment = TextAlignment.Right;
            }
            instPanel.Children.Add(instText);

            instBorder.Child = instPanel;
            blocks.Add(instBorder);
        }

        return blocks;
    }

    private static UIElement CreateSignatureBlock(double width)
    {
        var grid = new Grid
        {
            Margin = new Thickness(0, 24, 0, 0),
            Width = width
        };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(180) });

        var sigPanel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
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
}
