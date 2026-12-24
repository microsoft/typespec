// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package com.microsoft.typespec.http.client.generator.core.util;

import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClassType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientEnumValue;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientModel;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientModelProperty;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.EnumType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.IType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.PrimitiveType;
import java.util.Arrays;
import java.util.List;
import java.util.Map;
import java.util.Objects;
import org.junit.jupiter.api.Assertions;
import org.junit.jupiter.api.Test;

public class ModelTestCaseUtilTests {

    @Test
    public void requiredStringEncodedBooleansAreIncludedInModelJson() {
        ClientModel model = new ClientModel.Builder().name("EncodedValues")
            .properties(List.of(
                new ClientModelProperty.Builder().name("primitive")
                    .serializedName("primitive")
                    .wireType(PrimitiveType.BOOLEAN_AS_STRING)
                    .clientType(PrimitiveType.BOOLEAN)
                    .required(true)
                    .build(),
                new ClientModelProperty.Builder().name("boxed")
                    .serializedName("boxed")
                    .wireType(ClassType.BOOLEAN_AS_STRING)
                    .clientType(ClassType.BOOLEAN)
                    .required(true)
                    .build()))
            .build();

        Map<String, Object> json = ModelTestCaseUtil.jsonFromModel(model);
        for (String name : List.of("primitive", "boxed")) {
            Assertions.assertTrue(Objects.equals("true", json.get(name)) || Objects.equals("false", json.get(name)),
                json.toString());
        }
    }

    @Test
    public void stringEncodedBooleansUseJsonStrings() {
        for (IType type : List.of(PrimitiveType.BOOLEAN_AS_STRING, ClassType.BOOLEAN_AS_STRING)) {
            Object value = ModelTestCaseUtil.jsonFromType(0, type);
            Assertions.assertTrue(Objects.equals("true", value) || Objects.equals("false", value),
                String.valueOf(value));
        }
        Assertions.assertInstanceOf(Boolean.class, ModelTestCaseUtil.jsonFromType(0, PrimitiveType.BOOLEAN));
    }

    @Test
    public void testJsonFromEnumType() {
        EnumType type = new EnumType.Builder().elementType(ClassType.STRING)
            .values(Arrays.asList(new ClientEnumValue("200", "200"), new ClientEnumValue("404", "404")))
            .build();

        Object jsonObject = ModelTestCaseUtil.jsonFromType(0, type);
        Assertions.assertInstanceOf(String.class, jsonObject);
        Assertions.assertTrue(Objects.equals("200", jsonObject) || Objects.equals("404", jsonObject));

        type = new EnumType.Builder().elementType(ClassType.INTEGER)
            .values(Arrays.asList(new ClientEnumValue("200", "200"), new ClientEnumValue("404", "404")))
            .build();

        jsonObject = ModelTestCaseUtil.jsonFromType(0, type);
        Assertions.assertInstanceOf(Integer.class, jsonObject);
        Assertions.assertTrue(Objects.equals(200, jsonObject) || Objects.equals(404, jsonObject));
    }
}
