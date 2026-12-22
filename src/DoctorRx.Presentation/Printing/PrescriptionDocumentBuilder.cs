using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using DoctorRx.Application.DTOs;
using DoctorRx.Application.Interfaces;
using DoctorRx.Application.Services;
using DoctorRx.Presentation.Behaviors;

namespace DoctorRx.Presentation.Printing;

public static class PrescriptionDocumentBuilder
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
    private static readonly SolidColorBrush ObservationsBackgroundBrush = CreateFrozenBrush(0xFA, 0xFA, 0xFA);

    public static FixedDocument Build(
        PrescriptionDetailDto prescription,
        PrintPaperSize? paperSize = null,
        Thickness? margins = null,
        byte[]? logoBytes = null,
        byte[]? signatureBytes = null,
        PrintedAdviceLanguage adviceLanguage = PrintedAdviceLanguage.AsEntered,
        IReadOnlyList<string>? savedQuickPhrases = null)
    {
        if (prescription == null) throw new ArgumentNullException(nameof(prescription));

        paperSize ??= PrintPaperSize.A4;
        var effectiveMargins = margins ?? PrintOptions.DefaultMargins;
        double pageWidth = paperSize.WidthWpf;
        double pageHeight = paperSize.HeightWpf;
        double contentWidth = Math.Max(120.0, pageWidth - effectiveMargins.Left - effectiveMargins.Right);
        double bodyRootHeight = Math.Max(160.0, pageHeight - effectiveMargins.Top - effectiveMargins.Bottom);

        var doc = new FixedDocument();
        doc.DocumentPaginator.PageSize = new Size(pageWidth, pageHeight);

        var pageFooterRunList = new List<Run>();
        var blocksToPlace = CreateContentBlocks(prescription, contentWidth, adviceLanguage, savedQuickPhrases);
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
                ? CreateFirstPageHeader(prescription, contentWidth, logoBytes)
                : CreateContinuationHeader(prescription, contentWidth));
            header.Measure(new Size(contentWidth, double.PositiveInfinity));
            Grid.SetRow(header, 0);
            rootGrid.Children.Add(header);

            currentContentPanel = new StackPanel();
            Grid.SetRow(currentContentPanel, 1);
            rootGrid.Children.Add(currentContentPanel);

            var (footerElement, pageRun) = CreateFooter(prescription, currentPageIndex + 1, contentWidth);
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

    private static UIElement CreateFirstPageHeader(PrescriptionDetailDto prescription, double width, byte[]? logoBytes)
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
            Text = prescription.DoctorSnapshot?.ClinicName ?? "Medical Clinic",
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            Foreground = PrimaryTealDarkBrush,
            TextWrapping = TextWrapping.Wrap
        });
        docPanel.Children.Add(new TextBlock
        {
            Text = prescription.DoctorSnapshot?.Name ?? "Doctor",
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 2, 0, 0),
            TextWrapping = TextWrapping.Wrap
        });

        if (!string.IsNullOrWhiteSpace(prescription.DoctorSnapshot?.Qualification))
        {
            docPanel.Children.Add(new TextBlock
            {
                Text = prescription.DoctorSnapshot.Qualification,
                FontSize = 11,
                Foreground = SlateMediumBrush,
                TextWrapping = TextWrapping.Wrap
            });
        }

        if (!string.IsNullOrWhiteSpace(prescription.DoctorSnapshot?.Specialization))
        {
            docPanel.Children.Add(new TextBlock
            {
                Text = prescription.DoctorSnapshot.Specialization,
                FontSize = 11,
                Foreground = SlateMediumBrush,
                TextWrapping = TextWrapping.Wrap
            });
        }

        if (!string.IsNullOrWhiteSpace(prescription.DoctorSnapshot?.RegistrationNumber))
        {
            docPanel.Children.Add(new TextBlock
            {
                Text = $"Reg: {prescription.DoctorSnapshot.RegistrationNumber}",
                FontSize = 11,
                Foreground = SlateMediumBrush
            });
        }

        topGrid.Children.Add(docPanel);

        var rxMetaPanel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12, 0, 0, 0) };
        var localIssued = prescription.FinalizedAtUtc.ToLocalTime();
        rxMetaPanel.Children.Add(new TextBlock
        {
            Text = $"Issued: {localIssued:dd MMM yyyy h:mm tt}",
            FontWeight = FontWeights.SemiBold,
            FontSize = 11
        });
        rxMetaPanel.Children.Add(new TextBlock
        {
            Text = prescription.AmendmentNumber > 0
                ? $"Rx # {prescription.PrescriptionNumber} (Amended #{prescription.AmendmentNumber})"
                : $"Rx # {prescription.PrescriptionNumber}",
            FontSize = 11,
            Foreground = SlateMediumBrush,
            Margin = new Thickness(0, 2, 0, 0)
        });
        Grid.SetColumn(rxMetaPanel, 2);
        topGrid.Children.Add(rxMetaPanel);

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
            Text = prescription.PatientSnapshot?.Name ?? "Patient",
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
        pMrnPanel.Children.Add(new TextBlock { Text = "Record #", FontSize = 9, Foreground = SlateMediumBrush });
        pMrnPanel.Children.Add(new TextBlock { Text = MedicineInstructionFormatter.FormatRecordNumber(prescription.PatientId), FontWeight = FontWeights.SemiBold, FontSize = 12 });
        Grid.SetColumn(pMrnPanel, 3);
        patGrid.Children.Add(pMrnPanel);

        patBorder.Child = patGrid;
        Grid.SetRow(patBorder, 1);
        rootGrid.Children.Add(patBorder);

        border.Child = rootGrid;
        return border;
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

        grid.Children.Add(new TextBlock
        {
            Text = $"{prescription.DoctorSnapshot?.ClinicName ?? "Clinic"} - {prescription.DoctorSnapshot?.Name ?? "Doctor"}",
            FontWeight = FontWeights.Bold,
            FontSize = 11,
            Foreground = PrimaryTealDarkBrush,
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        var rightText = new TextBlock
        {
            Text = $"Patient: {prescription.PatientSnapshot?.Name} | Rx # {prescription.PrescriptionNumber}",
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

    private static (FrameworkElement Footer, Run PageRun) CreateFooter(PrescriptionDetailDto prescription, int initialPage, double width)
    {
        var grid = new Grid { Margin = new Thickness(0, 8, 0, 0), Width = width };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var leftText = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(prescription.DoctorSnapshot?.FooterText)
                ? string.Empty
                : prescription.DoctorSnapshot.FooterText,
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

    private static List<UIElement> CreateContentBlocks(
        PrescriptionDetailDto prescription,
        double width,
        PrintedAdviceLanguage adviceLanguage = PrintedAdviceLanguage.AsEntered,
        IReadOnlyList<string>? savedQuickPhrases = null)
    {
        var blocks = new List<UIElement>();

        // 1. Observations & Vitals (omitted if empty)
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

        medHeaderGrid.Children.Add(new Border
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
        });

        var medHeadingText = new TextBlock
        {
            Text = "Rx",
            FontWeight = FontWeights.Bold,
            FontSize = 13,
            Foreground = SlateDarkestBrush,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0)
        };
        Grid.SetColumn(medHeadingText, 1);
        medHeaderGrid.Children.Add(medHeadingText);
        blocks.Add(medHeaderGrid);

        // 3. Medicine Items (using shared MedicineInstructionFormatter; no repeated form/strength/duration)
        if (prescription.Items != null)
        {
            foreach (var item in prescription.Items)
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

                itemGrid.Children.Add(new TextBlock
                {
                    Text = $"{item.SortOrder}.",
                    FontWeight = FontWeights.Bold,
                    Foreground = PrimaryTealDarkBrush,
                    FontSize = 12
                });

                var detailPanel = new StackPanel();

                var titlePanel = new WrapPanel();
                var heading = MedicineInstructionFormatter.FormatHeading(item);
                if (!string.IsNullOrWhiteSpace(heading))
                {
                    titlePanel.Children.Add(new TextBlock
                    {
                        Text = heading,
                        FontWeight = FontWeights.Bold,
                        FontSize = 13,
                        Foreground = SlateDarkestBrush,
                        Margin = new Thickness(0, 0, 6, 0)
                    });
                }

                var genericSuffix = MedicineInstructionFormatter.FormatGenericSuffix(item.MedicineName, item.GenericName);
                if (!string.IsNullOrWhiteSpace(genericSuffix))
                {
                    titlePanel.Children.Add(new TextBlock
                    {
                        Text = genericSuffix,
                        FontSize = 11,
                        Foreground = SlateMediumBrush,
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }
                detailPanel.Children.Add(titlePanel);

                var instructionLine = MedicineInstructionFormatter.FormatInstructionLine(item);
                if (!string.IsNullOrWhiteSpace(instructionLine))
                {
                    bool hasUrdu = ContainsAnyUrduOrArabic(instructionLine);
                    bool startsUrdu = AutoFlowDirection.IsUrduOrArabic(instructionLine);
                    var instBlock = new TextBlock
                    {
                        Text = instructionLine,
                        FontWeight = FontWeights.Medium,
                        Foreground = SlateDarkBrush,
                        FontSize = 11.5,
                        LineHeight = hasUrdu ? 28 : 17,
                        LineStackingStrategy = hasUrdu
                            ? LineStackingStrategy.BlockLineHeight
                            : LineStackingStrategy.MaxHeight,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 2, 0, 0)
                    };
                    if (startsUrdu)
                    {
                        instBlock.FlowDirection = FlowDirection.RightToLeft;
                        instBlock.TextAlignment = TextAlignment.Right;
                    }
                    detailPanel.Children.Add(instBlock);
                }

                Grid.SetColumn(detailPanel, 1);
                itemGrid.Children.Add(detailPanel);

                itemBorder.Child = itemGrid;
                blocks.Add(itemBorder);
            }
        }

        // 4. General Advice & Follow-Up (omitted if empty; long advice splits cleanly across pages)
        var formattedAdvice = MedicineInstructionFormatter.FormatAdvice(
            prescription.GeneralAdvice,
            savedQuickPhrases,
            adviceLanguage);
        bool hasAdvice = !string.IsNullOrWhiteSpace(formattedAdvice);
        bool hasFollowUp = prescription.FollowUpDate.HasValue || !string.IsNullOrWhiteSpace(prescription.FollowUpText);

        if (hasAdvice)
        {
            var paragraphs = SplitTextIntoParagraphs(formattedAdvice!);
            for (int pIdx = 0; pIdx < paragraphs.Count; pIdx++)
            {
                bool isFirstPara = pIdx == 0;
                bool isLastPara = pIdx == paragraphs.Count - 1;

                var adviceBorder = new Border
                {
                    Background = BackgroundLightBrush,
                    BorderBrush = SlateBorderBrush,
                    BorderThickness = new Thickness(1, isFirstPara ? 1 : 0, 1, isLastPara && !hasFollowUp ? 1 : 0),
                    CornerRadius = new CornerRadius(
                        isFirstPara ? 4 : 0,
                        isFirstPara ? 4 : 0,
                        isLastPara && !hasFollowUp ? 4 : 0,
                        isLastPara && !hasFollowUp ? 4 : 0),
                    Padding = new Thickness(10, isFirstPara ? 8 : 2, 10, isLastPara ? 6 : 2),
                    Margin = new Thickness(0, isFirstPara ? 10 : 0, 0, 0),
                    Width = width
                };

                var advPanel = new StackPanel();
                if (isFirstPara)
                {
                    advPanel.Children.Add(new TextBlock
                    {
                        Text = "General Advice / ہدایات:",
                        FontWeight = FontWeights.Bold,
                        Foreground = SlateDarkestBrush,
                        FontSize = 11,
                        Margin = new Thickness(0, 0, 0, 3)
                    });
                }

                var advText = new TextBlock
                {
                    Text = paragraphs[pIdx],
                    FontSize = 12,
                    LineHeight = 28,
                    LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 2)
                };
                if (AutoFlowDirection.IsUrduOrArabic(paragraphs[pIdx]))
                {
                    advText.FlowDirection = FlowDirection.RightToLeft;
                    advText.TextAlignment = TextAlignment.Right;
                }
                advPanel.Children.Add(advText);

                adviceBorder.Child = advPanel;
                blocks.Add(adviceBorder);
            }
        }

        if (hasFollowUp)
        {
            var fuBorder = new Border
            {
                Background = BackgroundLightBrush,
                BorderBrush = SlateBorderBrush,
                BorderThickness = new Thickness(1, hasAdvice ? 0 : 1, 1, 1),
                CornerRadius = new CornerRadius(hasAdvice ? 0 : 4, hasAdvice ? 0 : 4, 4, 4),
                Padding = new Thickness(10, 4, 10, 8),
                Margin = new Thickness(0, hasAdvice ? 0 : 10, 0, 0),
                Width = width
            };

            var fuPanel = new WrapPanel();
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

            if (prescription.FollowUpDate.HasValue && !string.IsNullOrWhiteSpace(prescription.FollowUpText))
            {
                fuValue += $" ({prescription.FollowUpText})";
            }

            fuPanel.Children.Add(new TextBlock
            {
                Text = fuValue,
                FontWeight = FontWeights.Bold,
                Foreground = PrimaryTealDarkBrush,
                FontSize = 10
            });

            fuBorder.Child = fuPanel;
            blocks.Add(fuBorder);
        }

        return blocks;
    }

    internal static List<string> SplitTextIntoParagraphs(string text, int maxChunkChars = 280)
    {
        var result = new List<string>();
        var rawLines = text.Replace("\r\n", "\n").Split('\n');
        foreach (var rawLine in rawLines)
        {
            var line = rawLine.Trim();
            if (string.IsNullOrEmpty(line))
            {
                continue;
            }

            if (line.Length <= maxChunkChars)
            {
                result.Add(line);
                continue;
            }

            int start = 0;
            while (start < line.Length)
            {
                int remaining = line.Length - start;
                if (remaining <= maxChunkChars)
                {
                    result.Add(line.Substring(start).Trim());
                    break;
                }

                int splitAt = line.LastIndexOf(' ', start + maxChunkChars, Math.Min(maxChunkChars, start + maxChunkChars));
                if (splitAt <= start)
                {
                    splitAt = start + maxChunkChars;
                }
                result.Add(line.Substring(start, splitAt - start).Trim());
                start = splitAt + 1;
            }
        }

        if (result.Count == 0)
        {
            result.Add(text.Trim());
        }

        return result;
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

    private static bool ContainsAnyUrduOrArabic(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        foreach (char c in text)
        {
            if ((c >= '\u0600' && c <= '\u06FF') ||
                (c >= '\u0750' && c <= '\u077F') ||
                (c >= '\u08A0' && c <= '\u08FF') ||
                (c >= '\uFB50' && c <= '\uFDFF') ||
                (c >= '\uFE70' && c <= '\uFEFF'))
            {
                return true;
            }
        }
        return false;
    }
}
