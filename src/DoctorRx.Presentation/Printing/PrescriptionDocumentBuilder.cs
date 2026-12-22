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

public static class PrescriptionDocumentBuilder
{
    private static readonly FontFamily DefaultDocumentFont = new("pack://application:,,,/DoctorRx.Presentation;component/Resources/Fonts/#Noto Nastaliq Urdu, Segoe UI, Tahoma");
    private static readonly SolidColorBrush PrimaryTealDarkBrush = new(Color.FromRgb(0x0F, 0x76, 0x6E));
    private static readonly SolidColorBrush PrimaryTealUltraLightBrush = new(Color.FromRgb(0xCC, 0xFB, 0xF1));
    private static readonly SolidColorBrush SlateDarkestBrush = new(Color.FromRgb(0x0F, 0x17, 0x2A));
    private static readonly SolidColorBrush SlateDarkBrush = new(Color.FromRgb(0x33, 0x41, 0x55));
    private static readonly SolidColorBrush SlateMediumBrush = new(Color.FromRgb(0x64, 0x74, 0x8B));
    private static readonly SolidColorBrush SlateBorderBrush = new(Color.FromRgb(0xE2, 0xE8, 0xF0));
    private static readonly SolidColorBrush BackgroundLightBrush = new(Color.FromRgb(0xF8, 0xFA, 0xFC));

    public static FixedDocument Build(PrescriptionDetailDto prescription, PrintPaperSize? paperSize = null)
    {
        paperSize ??= PrintPaperSize.A4;
        double pageWidth = paperSize.WidthWpf;
        double pageHeight = paperSize.HeightWpf;

        // Margins: 36 WPF points
        const double marginX = 36.0;
        const double marginY = 32.0;
        double contentWidth = pageWidth - (marginX * 2);

        var doc = new FixedDocument();
        doc.DocumentPaginator.PageSize = new Size(pageWidth, pageHeight);

        // List of pages being built
        var pagePanels = new List<StackPanel>();
        var pageFooterRunList = new List<Run>();

        // Pre-create blocks to measure and flow
        var blocksToPlace = CreateContentBlocks(prescription, contentWidth);
        var signatureBlock = CreateSignatureBlock(contentWidth);

        // Footer height reservation (including margin)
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

            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Flow Body
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Footer

            // Header
            UIElement header = isFirst
                ? CreateFirstPageHeader(prescription, contentWidth)
                : CreateContinuationHeader(prescription, contentWidth);

            Grid.SetRow((FrameworkElement)header, 0);
            rootGrid.Children.Add(header);

            // Flow Body Container
            currentContentPanel = new StackPanel();
            Grid.SetRow(currentContentPanel, 1);
            rootGrid.Children.Add(currentContentPanel);

            // Footer
            var (footerElement, pageRun) = CreateFooter(prescription, currentPageIndex + 1);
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

        // 1. Start Page 1
        StartNewPage(isFirst: true);

        // Measure available body space on first page
        double AvailableBodyHeight(bool isFirst)
        {
            double headerH = isFirst ? EstimateFirstPageHeaderHeight(prescription) : 65.0;
            return (pageHeight - (marginY * 2)) - headerH - footerHeight;
        }

        double currentBodyHeight = 0;
        double availableHeight = AvailableBodyHeight(isFirst: true);

        // Measure signature block height
        signatureBlock.Measure(new Size(contentWidth, double.PositiveInfinity));
        double signatureBlockHeight = signatureBlock.DesiredSize.Height + 16.0;

        for (int i = 0; i < blocksToPlace.Count; i++)
        {
            var block = blocksToPlace[i];
            block.Measure(new Size(contentWidth, double.PositiveInfinity));
            double blockHeight = block.DesiredSize.Height;

            bool isLastBlock = (i == blocksToPlace.Count - 1);
            double requiredHeight = blockHeight;

            // If this is the last block, make sure it stays with the signature block (never split)
            if (isLastBlock)
            {
                requiredHeight += signatureBlockHeight;
            }

            if (currentBodyHeight + requiredHeight > availableHeight && currentBodyHeight > 0)
            {
                // Flow to new page
                StartNewPage(isFirst: false);
                availableHeight = AvailableBodyHeight(isFirst: false);
                currentBodyHeight = 0;
            }

            currentContentPanel.Children.Add(block);
            currentBodyHeight += blockHeight;
        }

        // Place Signature Block
        if (currentBodyHeight + signatureBlockHeight > availableHeight && currentBodyHeight > 0)
        {
            StartNewPage(isFirst: false);
        }
        currentContentPanel.Children.Add(signatureBlock);

        // Update all footer "Page X of Y" labels
        int totalPages = doc.Pages.Count;
        for (int p = 0; p < totalPages; p++)
        {
            pageFooterRunList[p].Text = $"Page {p + 1} of {totalPages}";
        }

        // Force measurement and arrangement for all pages
        foreach (var pc in doc.Pages)
        {
            var page = (FixedPage)pc.Child;
            page.Measure(new Size(pageWidth, pageHeight));
            page.Arrange(new Rect(new Point(0, 0), new Size(pageWidth, pageHeight)));
            page.UpdateLayout();
        }

        return doc;
    }

    private static UIElement CreateFirstPageHeader(PrescriptionDetailDto prescription, double width)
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

        // Row 0: Clinic & Doctor info + Date & Rx #
        var topGrid = new Grid();
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var docPanel = new StackPanel();
        var clinicText = new TextBlock
        {
            Text = prescription.DoctorSnapshot?.ClinicName ?? "Medical Clinic",
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            Foreground = PrimaryTealDarkBrush
        };
        var docName = new TextBlock
        {
            Text = prescription.DoctorSnapshot?.Name ?? "Doctor",
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 2, 0, 0)
        };
        var docQual = new TextBlock
        {
            Text = prescription.DoctorSnapshot?.Qualification ?? string.Empty,
            FontSize = 11,
            Foreground = SlateMediumBrush
        };
        var docSpec = new TextBlock
        {
            Text = prescription.DoctorSnapshot?.Specialization ?? string.Empty,
            FontSize = 11,
            Foreground = SlateMediumBrush
        };
        var docReg = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(prescription.DoctorSnapshot?.RegistrationNumber) ? string.Empty : $"Reg: {prescription.DoctorSnapshot.RegistrationNumber}",
            FontSize = 11,
            Foreground = SlateMediumBrush
        };

        docPanel.Children.Add(clinicText);
        docPanel.Children.Add(docName);
        if (!string.IsNullOrWhiteSpace(docQual.Text)) docPanel.Children.Add(docQual);
        if (!string.IsNullOrWhiteSpace(docSpec.Text)) docPanel.Children.Add(docSpec);
        if (!string.IsNullOrWhiteSpace(docReg.Text)) docPanel.Children.Add(docReg);
        topGrid.Children.Add(docPanel);

        var rxMetaPanel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        var dateText = new TextBlock
        {
            Text = $"Date: {prescription.PrescriptionDate:dd MMM yyyy}",
            FontWeight = FontWeights.SemiBold,
            FontSize = 12
        };
        var numText = new TextBlock
        {
            Text = $"Rx # {prescription.PrescriptionNumber}",
            FontSize = 11,
            Foreground = SlateMediumBrush,
            Margin = new Thickness(0, 2, 0, 0)
        };
        rxMetaPanel.Children.Add(dateText);
        rxMetaPanel.Children.Add(numText);
        Grid.SetColumn(rxMetaPanel, 1);
        topGrid.Children.Add(rxMetaPanel);

        Grid.SetRow(topGrid, 0);
        rootGrid.Children.Add(topGrid);

        // Row 1: Patient Demographics box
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
        pNamePanel.Children.Add(new TextBlock { Text = prescription.PatientSnapshot?.Name ?? "Patient", FontWeight = FontWeights.Bold, FontSize = 13 });
        Grid.SetColumn(pNamePanel, 0);
        patGrid.Children.Add(pNamePanel);

        var pAgePanel = new StackPanel();
        pAgePanel.Children.Add(new TextBlock { Text = "Age", FontSize = 9, Foreground = SlateMediumBrush });
        pAgePanel.Children.Add(new TextBlock { Text = prescription.PatientSnapshot?.AgeText ?? "-", FontWeight = FontWeights.SemiBold, FontSize = 12 });
        Grid.SetColumn(pAgePanel, 1);
        patGrid.Children.Add(pAgePanel);

        var pGenPanel = new StackPanel();
        pGenPanel.Children.Add(new TextBlock { Text = "Gender", FontSize = 9, Foreground = SlateMediumBrush });
        pGenPanel.Children.Add(new TextBlock { Text = prescription.PatientSnapshot?.Gender.ToString() ?? "-", FontWeight = FontWeights.SemiBold, FontSize = 12 });
        Grid.SetColumn(pGenPanel, 2);
        patGrid.Children.Add(pGenPanel);

        var pMrnPanel = new StackPanel();
        pMrnPanel.Children.Add(new TextBlock { Text = "MRN", FontSize = 9, Foreground = SlateMediumBrush });
        pMrnPanel.Children.Add(new TextBlock { Text = $"MR-{prescription.PatientId:D5}", FontWeight = FontWeights.SemiBold, FontSize = 12 });
        Grid.SetColumn(pMrnPanel, 3);
        patGrid.Children.Add(pMrnPanel);

        patBorder.Child = patGrid;
        Grid.SetRow(patBorder, 1);
        rootGrid.Children.Add(patBorder);

        border.Child = rootGrid;
        return border;
    }

    private static double EstimateFirstPageHeaderHeight(PrescriptionDetailDto prescription)
    {
        // Clinic info + Demographics box ~ 170 WPF units
        return 175.0;
    }

    private static UIElement CreateContinuationHeader(PrescriptionDetailDto prescription, double width)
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
            Text = $"{prescription.DoctorSnapshot?.ClinicName ?? "Clinic"} - {prescription.DoctorSnapshot?.Name ?? "Doctor"}",
            FontWeight = FontWeights.Bold,
            FontSize = 11,
            Foreground = PrimaryTealDarkBrush
        });
        grid.Children.Add(leftPanel);

        var rightPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        rightPanel.Children.Add(new TextBlock
        {
            Text = $"Patient: {prescription.PatientSnapshot?.Name} | Rx # {prescription.PrescriptionNumber}",
            FontSize = 11,
            Foreground = SlateDarkBrush
        });
        Grid.SetColumn(rightPanel, 1);
        grid.Children.Add(rightPanel);

        border.Child = grid;
        return border;
    }

    private static (UIElement Footer, Run PageRun) CreateFooter(PrescriptionDetailDto prescription, int initialPage)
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

    private static List<UIElement> CreateContentBlocks(PrescriptionDetailDto prescription, double width)
    {
        var blocks = new List<UIElement>();

        // 1. Observations & Vitals (if not empty)
        bool hasObservations = !string.IsNullOrWhiteSpace(prescription.ChiefComplaints) ||
                               !string.IsNullOrWhiteSpace(prescription.ClinicalNotes) ||
                               !string.IsNullOrWhiteSpace(prescription.BloodPressure) ||
                               !string.IsNullOrWhiteSpace(prescription.Temperature) ||
                               !string.IsNullOrWhiteSpace(prescription.WeightKg) ||
                               !string.IsNullOrWhiteSpace(prescription.PulseRate);

        if (hasObservations)
        {
            var obsBorder = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xFA, 0xFA, 0xFA)),
                BorderBrush = SlateBorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(0, 0, 0, 10),
                Width = width
            };

            var obsPanel = new StackPanel();
            obsPanel.Children.Add(new TextBlock
            {
                Text = "Observations & Vitals:",
                FontWeight = FontWeights.SemiBold,
                Foreground = SlateDarkBrush,
                FontSize = 10
            });

            var vitalsList = new List<string>();
            if (!string.IsNullOrWhiteSpace(prescription.BloodPressure)) vitalsList.Add($"BP: {prescription.BloodPressure}");
            if (!string.IsNullOrWhiteSpace(prescription.PulseRate)) vitalsList.Add($"Pulse: {prescription.PulseRate} bpm");
            if (!string.IsNullOrWhiteSpace(prescription.Temperature)) vitalsList.Add($"Temp: {prescription.Temperature} °F");
            if (!string.IsNullOrWhiteSpace(prescription.WeightKg)) vitalsList.Add($"Weight: {prescription.WeightKg} kg");

            if (vitalsList.Count > 0)
            {
                obsPanel.Children.Add(new TextBlock
                {
                    Text = string.Join("  |  ", vitalsList),
                    FontSize = 10,
                    FontWeight = FontWeights.Medium,
                    Foreground = PrimaryTealDarkBrush,
                    Margin = new Thickness(0, 2, 0, 0)
                });
            }

            if (!string.IsNullOrWhiteSpace(prescription.ChiefComplaints))
            {
                obsPanel.Children.Add(new TextBlock
                {
                    Text = $"Complaints: {prescription.ChiefComplaints}",
                    FontSize = 11,
                    Foreground = SlateDarkestBrush,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 2, 0, 0)
                });
            }

            if (!string.IsNullOrWhiteSpace(prescription.ClinicalNotes))
            {
                obsPanel.Children.Add(new TextBlock
                {
                    Text = $"Notes: {prescription.ClinicalNotes}",
                    FontSize = 10,
                    Foreground = SlateDarkBrush,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 2, 0, 0)
                });
            }

            obsBorder.Child = obsPanel;
            blocks.Add(obsBorder);
        }

        // 2. Prescribed Medications Header
        var medHeaderGrid = new Grid { Margin = new Thickness(0, 4, 0, 8), Width = width };
        medHeaderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        medHeaderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var rxBadge = new Border
        {
            Width = 24,
            Height = 24,
            Background = PrimaryTealUltraLightBrush,
            CornerRadius = new CornerRadius(12),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = "Rx",
                FontWeight = FontWeights.Bold,
                Foreground = PrimaryTealDarkBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 11
            }
        };
        medHeaderGrid.Children.Add(rxBadge);

        var medHeadingText = new TextBlock
        {
            Text = "Prescribed Medications",
            FontWeight = FontWeights.Bold,
            FontSize = 13,
            Foreground = SlateDarkestBrush,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0)
        };
        Grid.SetColumn(medHeadingText, 1);
        medHeaderGrid.Children.Add(medHeadingText);

        blocks.Add(medHeaderGrid);

        // 3. Medicine Items
        if (prescription.Items != null)
        {
            for (int i = 0; i < prescription.Items.Count; i++)
            {
                var item = prescription.Items[i];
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

                // Index
                itemGrid.Children.Add(new TextBlock
                {
                    Text = $"{item.SortOrder}.",
                    FontWeight = FontWeights.Bold,
                    Foreground = PrimaryTealDarkBrush,
                    FontSize = 12
                });

                // Detail Panel
                var detailPanel = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };

                var titlePanel = new StackPanel { Orientation = Orientation.Horizontal };
                titlePanel.Children.Add(new TextBlock
                {
                    Text = item.Form,
                    FontWeight = FontWeights.Bold,
                    Foreground = PrimaryTealDarkBrush,
                    FontSize = 12,
                    Margin = new Thickness(0, 0, 4, 0)
                });
                titlePanel.Children.Add(new TextBlock
                {
                    Text = item.MedicineName,
                    FontWeight = FontWeights.Bold,
                    FontSize = 13,
                    Foreground = SlateDarkestBrush,
                    Margin = new Thickness(0, 0, 6, 0)
                });
                if (!string.IsNullOrWhiteSpace(item.Strength))
                {
                    titlePanel.Children.Add(new TextBlock
                    {
                        Text = item.Strength,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = SlateMediumBrush,
                        FontSize = 12,
                        Margin = new Thickness(0, 0, 6, 0)
                    });
                }
                if (!string.IsNullOrWhiteSpace(item.GenericName))
                {
                    titlePanel.Children.Add(new TextBlock
                    {
                        Text = $"({item.GenericName})",
                        FontSize = 11,
                        Foreground = SlateMediumBrush,
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }
                detailPanel.Children.Add(titlePanel);

                // Dose / frequency / route
                var directions = $"{item.Dose} - {item.Frequency}" + (string.IsNullOrWhiteSpace(item.Route) ? "" : $" ({item.Route})");
                detailPanel.Children.Add(new TextBlock
                {
                    Text = directions,
                    FontWeight = FontWeights.Medium,
                    Foreground = SlateDarkBrush,
                    FontSize = 11,
                    Margin = new Thickness(0, 2, 0, 0)
                });

                // Instructions (Urdu / English support with LineHeight / LineStackingStrategy to avoid overlap)
                if (!string.IsNullOrWhiteSpace(item.Instructions))
                {
                    var instBlock = new TextBlock
                    {
                        Text = item.Instructions,
                        Foreground = PrimaryTealDarkBrush,
                        FontSize = 12,
                        LineHeight = 24,
                        LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 2, 0, 0)
                    };
                    if (AutoFlowDirection.IsUrduOrArabic(item.Instructions))
                    {
                        instBlock.FlowDirection = FlowDirection.RightToLeft;
                        instBlock.TextAlignment = TextAlignment.Right;
                    }
                    detailPanel.Children.Add(instBlock);
                }

                Grid.SetColumn(detailPanel, 1);
                itemGrid.Children.Add(detailPanel);

                // Duration
                if (!string.IsNullOrWhiteSpace(item.Duration))
                {
                    var durBlock = new TextBlock
                    {
                        Text = item.Duration,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = SlateMediumBrush,
                        FontSize = 11,
                        VerticalAlignment = VerticalAlignment.Top
                    };
                    Grid.SetColumn(durBlock, 2);
                    itemGrid.Children.Add(durBlock);
                }

                itemBorder.Child = itemGrid;
                blocks.Add(itemBorder);
            }
        }

        // 4. General Advice & Follow-Up (if not empty)
        bool hasAdvice = !string.IsNullOrWhiteSpace(prescription.GeneralAdvice);
        bool hasFollowUp = prescription.FollowUpDate.HasValue || !string.IsNullOrWhiteSpace(prescription.FollowUpText);

        if (hasAdvice || hasFollowUp)
        {
            var adviceBorder = new Border
            {
                Background = BackgroundLightBrush,
                BorderBrush = SlateBorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 10, 0, 0),
                Width = width
            };

            var advPanel = new StackPanel();

            if (hasAdvice)
            {
                advPanel.Children.Add(new TextBlock
                {
                    Text = "General Advice / ہدایات:",
                    FontWeight = FontWeights.Bold,
                    Foreground = SlateDarkestBrush,
                    FontSize = 11,
                    Margin = new Thickness(0, 0, 0, 3)
                });

                var advText = new TextBlock
                {
                    Text = prescription.GeneralAdvice,
                    FontSize = 12,
                    LineHeight = 24,
                    LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 6)
                };
                if (AutoFlowDirection.IsUrduOrArabic(prescription.GeneralAdvice))
                {
                    advText.FlowDirection = FlowDirection.RightToLeft;
                    advText.TextAlignment = TextAlignment.Right;
                }
                advPanel.Children.Add(advText);
            }

            if (hasFollowUp)
            {
                var fuPanel = new StackPanel { Orientation = Orientation.Horizontal };
                fuPanel.Children.Add(new TextBlock
                {
                    Text = "Follow-up: ",
                    FontWeight = FontWeights.Bold,
                    Foreground = SlateDarkBrush,
                    FontSize = 10
                });

                string fuValue = prescription.FollowUpDate.HasValue
                    ? prescription.FollowUpDate.Value.ToString("dd MMM yyyy", CultureInfo.InvariantCulture)
                    : prescription.FollowUpText!;

                fuPanel.Children.Add(new TextBlock
                {
                    Text = fuValue,
                    FontWeight = FontWeights.Bold,
                    Foreground = PrimaryTealDarkBrush,
                    FontSize = 10
                });
                advPanel.Children.Add(fuPanel);
            }

            adviceBorder.Child = advPanel;
            blocks.Add(adviceBorder);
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
